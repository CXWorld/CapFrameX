/*
 * VK_LAYER_capframex_capture: an implicit Vulkan layer that measures when a game presents.
 *
 * It is loaded into every Vulkan process of the user, so the rules are those of a guest:
 *   - it changes nothing the application asked for and adds no extension - with one exception
 *     that has to be switched on per program, the display times of present_timing.h;
 *   - it reads the keyboard only for hotkeys the service wants, while the program has the focus
 *     (keys.c), and takes no key away from it;
 *   - it starts no thread, writes nothing to stdout or stderr and allocates nothing per frame;
 *   - a present costs two clock readings and a few stores until the daemon asks for frames;
 *   - it never waits for the daemon (link.c).
 *
 * Objects are found by their dispatch key, the pointer every dispatchable Vulkan handle starts
 * with: an instance shares it with its physical devices, a device with its queues. That is how a
 * queue leads to its device without tracking queues, and a physical device to its instance.
 */
#define _GNU_SOURCE
#include <pthread.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "keys.h"
#include "layer.h"
#include "present_timing.h"

#define CFX_EXPORT __attribute__((visibility("default")))
#define DISPATCH_KEY(handle) (*(void**)(handle))

/* Instances and devices: read by every call, written when one is created or destroyed. */
static pthread_rwlock_t objects_lock = PTHREAD_RWLOCK_INITIALIZER;
static layer_instance* instances;
static layer_device* devices;

/* Swap chains and the link to the daemon. */
static pthread_mutex_t state_lock = PTHREAD_MUTEX_INITIALIZER;
static layer_swapchain* swapchains;
static uint32_t last_swapchain_id;

static uint64_t now_ns(void) {
    struct timespec time;
    clock_gettime(CLOCK_MONOTONIC, &time);
    return (uint64_t)time.tv_sec * 1000000000ull + (uint64_t)time.tv_nsec;
}

static layer_instance* find_instance(void* key) {
    layer_instance* found = NULL;

    pthread_rwlock_rdlock(&objects_lock);

    for (layer_instance* instance = instances; instance != NULL; instance = instance->next) {
        if (instance->key == key) {
            found = instance;
            break;
        }
    }

    /* A loader that wraps physical devices differently still has only one instance to mean. */
    if (found == NULL && instances != NULL && instances->next == NULL) {
        found = instances;
    }

    pthread_rwlock_unlock(&objects_lock);
    return found;
}

static layer_device* find_device(void* key) {
    layer_device* found = NULL;

    pthread_rwlock_rdlock(&objects_lock);

    for (layer_device* device = devices; device != NULL; device = device->next) {
        if (device->key == key) {
            found = device;
            break;
        }
    }

    pthread_rwlock_unlock(&objects_lock);
    return found;
}

/* Called with state_lock held. */
static layer_swapchain* find_swapchain(VkDevice device, VkSwapchainKHR handle) {
    for (layer_swapchain* swapchain = swapchains; swapchain != NULL; swapchain = swapchain->next) {
        if (swapchain->handle == handle && swapchain->device == device) {
            return swapchain;
        }
    }

    return NULL;
}

/* Takes a swap chain out of the list and tells the daemon. Called with state_lock held. */
static void forget_swapchain(layer_swapchain* gone, uint64_t now) {
    for (layer_swapchain** link = &swapchains; *link != NULL; link = &(*link)->next) {
        if (*link == gone) {
            *link = gone->next;
            break;
        }
    }

    /* Its last frames leave before the message that it is gone: those that still waited for a
     * display time, then what is buffered. */
    cfx_timing_swapchain_destroyed(gone, now);
    cfx_link_flush(now);
    gone->info.state = CFX_SWAPCHAIN_DESTROYED;
    cfx_link_send_swapchain(&gone->info);
    free(gone);
}

void cfx_layer_resend_swapchains(void) {
    for (layer_swapchain* swapchain = swapchains; swapchain != NULL; swapchain = swapchain->next) {
        cfx_link_send_swapchain(&swapchain->info);
    }
}

static bool named(const char* const* names, uint32_t count, const char* name) {
    for (uint32_t index = 0; index < count; index++) {
        if (names[index] != NULL && strcmp(names[index], name) == 0) {
            return true;
        }
    }

    return false;
}

static VKAPI_ATTR VkResult VKAPI_CALL layer_CreateInstance(
    const VkInstanceCreateInfo* create_info, const VkAllocationCallbacks* allocator, VkInstance* instance) {
    VkLayerInstanceCreateInfo* chain = (VkLayerInstanceCreateInfo*)create_info->pNext;

    while (chain != NULL
           && !(chain->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && chain->function == VK_LAYER_LINK_INFO)) {
        chain = (VkLayerInstanceCreateInfo*)chain->pNext;
    }

    if (chain == NULL || chain->u.pLayerInfo == NULL) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    PFN_vkGetInstanceProcAddr next_gipa = chain->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    PFN_vkCreateInstance next_create = (PFN_vkCreateInstance)next_gipa(VK_NULL_HANDLE, "vkCreateInstance");

    if (next_create == NULL) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    /* Display times need two instance extensions an application may not have asked for. */
    const VkInstanceCreateInfo* used = create_info;
    VkInstanceCreateInfo extended;
    const char* added[2];
    const char** names = NULL;
    uint32_t added_count = cfx_timing_instance_extensions(create_info, added);

    if (added_count > 0) {
        names = malloc((create_info->enabledExtensionCount + added_count) * sizeof(*names));

        if (names != NULL) {
            if (create_info->enabledExtensionCount > 0) {
                memcpy(names, create_info->ppEnabledExtensionNames, create_info->enabledExtensionCount * sizeof(*names));
            }

            memcpy(names + create_info->enabledExtensionCount, added, added_count * sizeof(*names));
            extended = *create_info;
            extended.enabledExtensionCount = create_info->enabledExtensionCount + added_count;
            extended.ppEnabledExtensionNames = names;
            used = &extended;
        }
    }

    /* The next layer finds its own link in the same structure. */
    VkLayerInstanceLink* own_link = chain->u.pLayerInfo;

    chain->u.pLayerInfo = own_link->pNext;

    VkResult result = next_create(used, allocator, instance);

    if (result != VK_SUCCESS && used != create_info) {
        /* Not with the layer's additions, then: the application gets exactly what it asked for. */
        cfx_log("present timing: the instance cannot be created with the extensions it needs (%d)", (int)result);
        used = create_info;
        chain->u.pLayerInfo = own_link->pNext;
        result = next_create(create_info, allocator, instance);
    }

    bool surface_capabilities2 =
        cfx_timing_requested()
        && named(used->ppEnabledExtensionNames, used->enabledExtensionCount, VK_KHR_GET_SURFACE_CAPABILITIES_2_EXTENSION_NAME);

    free(names);

    if (result != VK_SUCCESS) {
        return result;
    }

    layer_instance* data = calloc(1, sizeof(*data));
    PFN_vkDestroyInstance next_destroy = (PFN_vkDestroyInstance)next_gipa(*instance, "vkDestroyInstance");

    if (data == NULL) {
        if (next_destroy != NULL) {
            next_destroy(*instance, allocator);
        }

        return VK_ERROR_OUT_OF_HOST_MEMORY;
    }

    data->key = DISPATCH_KEY(*instance);
    data->handle = *instance;
    data->GetInstanceProcAddr = next_gipa;
    data->DestroyInstance = next_destroy;
    data->GetPhysicalDeviceProperties =
        (PFN_vkGetPhysicalDeviceProperties)next_gipa(*instance, "vkGetPhysicalDeviceProperties");
    data->EnumerateDeviceExtensionProperties =
        (PFN_vkEnumerateDeviceExtensionProperties)next_gipa(*instance, "vkEnumerateDeviceExtensionProperties");

    if (surface_capabilities2) {
        data->GetPhysicalDeviceSurfaceCapabilities2KHR = (PFN_vkGetPhysicalDeviceSurfaceCapabilities2KHR)next_gipa(
            *instance, "vkGetPhysicalDeviceSurfaceCapabilities2KHR");
    }

    data->CreateXlibSurfaceKHR = next_gipa(*instance, "vkCreateXlibSurfaceKHR");
    data->CreateXcbSurfaceKHR = next_gipa(*instance, "vkCreateXcbSurfaceKHR");
    data->CreateWaylandSurfaceKHR = next_gipa(*instance, "vkCreateWaylandSurfaceKHR");
    data->DestroySurfaceKHR = (PFN_vkDestroySurfaceKHR)next_gipa(*instance, "vkDestroySurfaceKHR");

    pthread_rwlock_wrlock(&objects_lock);
    data->next = instances;
    instances = data;
    pthread_rwlock_unlock(&objects_lock);

    const VkApplicationInfo* application = create_info->pApplicationInfo;

    pthread_mutex_lock(&state_lock);

    if (application != NULL) {
        cfx_link_set_application(application->pApplicationName, application->applicationVersion,
                                 application->pEngineName, application->engineVersion, application->apiVersion);
    } else {
        cfx_link_set_application(NULL, 0, NULL, 0, 0);
    }

    pthread_mutex_unlock(&state_lock);
    return VK_SUCCESS;
}

static VKAPI_ATTR void VKAPI_CALL layer_DestroyInstance(VkInstance instance, const VkAllocationCallbacks* allocator) {
    if (instance == VK_NULL_HANDLE) {
        return;
    }

    void* key = DISPATCH_KEY(instance);
    layer_instance* data = NULL;

    pthread_rwlock_wrlock(&objects_lock);

    for (layer_instance** link = &instances; *link != NULL; link = &(*link)->next) {
        if ((*link)->key == key) {
            data = *link;
            *link = data->next;
            break;
        }
    }

    pthread_rwlock_unlock(&objects_lock);

    if (data == NULL) {
        return;
    }

    pthread_mutex_lock(&state_lock);
    cfx_keys_instance_destroyed(instance);
    pthread_mutex_unlock(&state_lock);

    if (data->DestroyInstance != NULL) {
        data->DestroyInstance(instance, allocator);
    }

    free(data);
}

/*
 * Surfaces: which window the program shows, for its keys. vulkan_xlib.h, vulkan_xcb.h and
 * vulkan_wayland.h say what these look like; their layout is part of Vulkan's ABI.
 */
typedef struct {
    VkStructureType sType;
    const void* pNext;
    VkFlags flags;
    void* dpy;
    unsigned long window;
} xlib_surface_info;

typedef struct {
    VkStructureType sType;
    const void* pNext;
    VkFlags flags;
    void* connection;
    uint32_t window;
} xcb_surface_info;

typedef struct {
    VkStructureType sType;
    const void* pNext;
    VkFlags flags;
    void* display;
    void* surface;
} wayland_surface_info;

typedef VkResult(VKAPI_PTR* create_surface)(VkInstance, const void*, const VkAllocationCallbacks*, VkSurfaceKHR*);

static VKAPI_ATTR VkResult VKAPI_CALL layer_CreateXlibSurfaceKHR(
    VkInstance instance, const xlib_surface_info* info, const VkAllocationCallbacks* allocator, VkSurfaceKHR* surface) {
    layer_instance* data = find_instance(DISPATCH_KEY(instance));
    VkResult result = data != NULL && data->CreateXlibSurfaceKHR != NULL
        ? ((create_surface)data->CreateXlibSurfaceKHR)(instance, info, allocator, surface)
        : VK_ERROR_EXTENSION_NOT_PRESENT;

    if (result == VK_SUCCESS) {
        pthread_mutex_lock(&state_lock);
        cfx_keys_x11_surface(instance, *surface, info->dpy, (uint32_t)info->window);
        pthread_mutex_unlock(&state_lock);
    }

    return result;
}

static VKAPI_ATTR VkResult VKAPI_CALL layer_CreateXcbSurfaceKHR(
    VkInstance instance, const xcb_surface_info* info, const VkAllocationCallbacks* allocator, VkSurfaceKHR* surface) {
    layer_instance* data = find_instance(DISPATCH_KEY(instance));
    VkResult result = data != NULL && data->CreateXcbSurfaceKHR != NULL
        ? ((create_surface)data->CreateXcbSurfaceKHR)(instance, info, allocator, surface)
        : VK_ERROR_EXTENSION_NOT_PRESENT;

    if (result == VK_SUCCESS) {
        pthread_mutex_lock(&state_lock);
        cfx_keys_x11_surface(instance, *surface, NULL, info->window);
        pthread_mutex_unlock(&state_lock);
    }

    return result;
}

static VKAPI_ATTR VkResult VKAPI_CALL layer_CreateWaylandSurfaceKHR(
    VkInstance instance, const wayland_surface_info* info, const VkAllocationCallbacks* allocator,
    VkSurfaceKHR* surface) {
    layer_instance* data = find_instance(DISPATCH_KEY(instance));
    VkResult result = data != NULL && data->CreateWaylandSurfaceKHR != NULL
        ? ((create_surface)data->CreateWaylandSurfaceKHR)(instance, info, allocator, surface)
        : VK_ERROR_EXTENSION_NOT_PRESENT;

    if (result == VK_SUCCESS) {
        pthread_mutex_lock(&state_lock);
        cfx_keys_wayland_surface(instance, *surface, info->display);
        pthread_mutex_unlock(&state_lock);
    }

    return result;
}

static VKAPI_ATTR void VKAPI_CALL layer_DestroySurfaceKHR(
    VkInstance instance, VkSurfaceKHR surface, const VkAllocationCallbacks* allocator) {
    layer_instance* data = find_instance(DISPATCH_KEY(instance));

    if (surface != VK_NULL_HANDLE) {
        pthread_mutex_lock(&state_lock);
        cfx_keys_surface_destroyed(surface);
        pthread_mutex_unlock(&state_lock);
    }

    if (data != NULL && data->DestroySurfaceKHR != NULL) {
        data->DestroySurfaceKHR(instance, surface, allocator);
    }
}

/* The functions above, where the next layer has them: an application asks for one to learn whether
 * the window system is there. */
static PFN_vkVoidFunction surface_function(const layer_instance* instance, const char* name) {
    const struct {
        const char* name;
        PFN_vkVoidFunction next;
        PFN_vkVoidFunction own;
    } functions[] = {
        {"vkCreateXlibSurfaceKHR", instance->CreateXlibSurfaceKHR, (PFN_vkVoidFunction)layer_CreateXlibSurfaceKHR},
        {"vkCreateXcbSurfaceKHR", instance->CreateXcbSurfaceKHR, (PFN_vkVoidFunction)layer_CreateXcbSurfaceKHR},
        {"vkCreateWaylandSurfaceKHR", instance->CreateWaylandSurfaceKHR,
         (PFN_vkVoidFunction)layer_CreateWaylandSurfaceKHR},
        {"vkDestroySurfaceKHR", (PFN_vkVoidFunction)instance->DestroySurfaceKHR,
         (PFN_vkVoidFunction)layer_DestroySurfaceKHR},
    };

    for (size_t index = 0; index < sizeof(functions) / sizeof(functions[0]); index++) {
        if (functions[index].next != NULL && strcmp(name, functions[index].name) == 0) {
            return functions[index].own;
        }
    }

    return NULL;
}

static VKAPI_ATTR VkResult VKAPI_CALL layer_CreateDevice(
    VkPhysicalDevice physical_device, const VkDeviceCreateInfo* create_info,
    const VkAllocationCallbacks* allocator, VkDevice* device) {
    VkLayerDeviceCreateInfo* chain = (VkLayerDeviceCreateInfo*)create_info->pNext;

    while (chain != NULL
           && !(chain->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO && chain->function == VK_LAYER_LINK_INFO)) {
        chain = (VkLayerDeviceCreateInfo*)chain->pNext;
    }

    layer_instance* instance = find_instance(DISPATCH_KEY(physical_device));

    if (chain == NULL || chain->u.pLayerInfo == NULL || instance == NULL) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    PFN_vkGetInstanceProcAddr next_gipa = chain->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    PFN_vkGetDeviceProcAddr next_gdpa = chain->u.pLayerInfo->pfnNextGetDeviceProcAddr;
    PFN_vkCreateDevice next_create = (PFN_vkCreateDevice)next_gipa(instance->handle, "vkCreateDevice");

    if (next_create == NULL) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    /* Display times: the device is created with the extension, if it has it. */
    cfx_timing_device_request timing_request = {.extensions = NULL};
    cfx_timing_device_plan timing = cfx_timing_device_request_for(instance, physical_device, create_info, &timing_request);
    VkLayerDeviceLink* own_link = chain->u.pLayerInfo;

    chain->u.pLayerInfo = own_link->pNext;

    VkResult result = next_create(
        physical_device, timing == CFX_TIMING_DEVICE_EXTENDED ? &timing_request.info : create_info, allocator, device);

    if (result != VK_SUCCESS && timing == CFX_TIMING_DEVICE_EXTENDED) {
        cfx_log("present timing: the device cannot be created with it (%d)", (int)result);
        timing = CFX_TIMING_DEVICE_WITHOUT;
        chain->u.pLayerInfo = own_link->pNext;
        result = next_create(physical_device, create_info, allocator, device);
    }

    free(timing_request.extensions);

    if (result != VK_SUCCESS) {
        return result;
    }

    layer_device* data = calloc(1, sizeof(*data));
    PFN_vkDestroyDevice next_destroy = (PFN_vkDestroyDevice)next_gdpa(*device, "vkDestroyDevice");

    if (data == NULL) {
        if (next_destroy != NULL) {
            next_destroy(*device, allocator);
        }

        return VK_ERROR_OUT_OF_HOST_MEMORY;
    }

    data->key = DISPATCH_KEY(*device);
    data->handle = *device;
    data->physical_device = physical_device;
    data->GetDeviceProcAddr = next_gdpa;
    data->DestroyDevice = next_destroy;
    data->CreateSwapchainKHR = (PFN_vkCreateSwapchainKHR)next_gdpa(*device, "vkCreateSwapchainKHR");
    data->DestroySwapchainKHR = (PFN_vkDestroySwapchainKHR)next_gdpa(*device, "vkDestroySwapchainKHR");
    data->QueuePresentKHR = (PFN_vkQueuePresentKHR)next_gdpa(*device, "vkQueuePresentKHR");

    if (instance->GetPhysicalDeviceProperties != NULL) {
        VkPhysicalDeviceProperties properties;

        instance->GetPhysicalDeviceProperties(physical_device, &properties);
        data->vendor_id = properties.vendorID;
        data->device_id = properties.deviceID;
        data->driver_version = properties.driverVersion;
        memcpy(data->gpu_name, properties.deviceName, sizeof(data->gpu_name));
        data->gpu_name[sizeof(data->gpu_name) - 1] = '\0';
    }

    cfx_log("device created on %s", data->gpu_name);

    if (timing != CFX_TIMING_DEVICE_WITHOUT) {
        cfx_timing_device_created(data, instance, next_gdpa);
    }

    pthread_rwlock_wrlock(&objects_lock);
    data->next = devices;
    devices = data;
    pthread_rwlock_unlock(&objects_lock);
    return VK_SUCCESS;
}

static VKAPI_ATTR void VKAPI_CALL layer_DestroyDevice(VkDevice device, const VkAllocationCallbacks* allocator) {
    if (device == VK_NULL_HANDLE) {
        return;
    }

    void* key = DISPATCH_KEY(device);
    layer_device* data = NULL;

    pthread_rwlock_wrlock(&objects_lock);

    for (layer_device** link = &devices; *link != NULL; link = &(*link)->next) {
        if ((*link)->key == key) {
            data = *link;
            *link = data->next;
            break;
        }
    }

    pthread_rwlock_unlock(&objects_lock);

    if (data == NULL) {
        return;
    }

    /* An application destroys its swap chains first; one that does not must not leave them listed. */
    uint64_t now = now_ns();

    pthread_mutex_lock(&state_lock);

    for (layer_swapchain* swapchain = swapchains; swapchain != NULL;) {
        layer_swapchain* next = swapchain->next;

        if (swapchain->device == device) {
            forget_swapchain(swapchain, now);
        }

        swapchain = next;
    }

    pthread_mutex_unlock(&state_lock);

    if (data->DestroyDevice != NULL) {
        data->DestroyDevice(device, allocator);
    }

    free(data);
}

static VKAPI_ATTR VkResult VKAPI_CALL layer_CreateSwapchainKHR(
    VkDevice device, const VkSwapchainCreateInfoKHR* create_info, const VkAllocationCallbacks* allocator,
    VkSwapchainKHR* swapchain) {
    layer_device* data = find_device(DISPATCH_KEY(device));

    if (data == NULL || data->CreateSwapchainKHR == NULL) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    /* Display times: the swap chain is created for them, if its surface delivers them. */
    VkSwapchainCreateInfoKHR timed;
    uint32_t stages = 0;
    bool with_timing = cfx_timing_swapchain_request_for(data, create_info, &timed, &stages);
    VkResult result = data->CreateSwapchainKHR(device, with_timing ? &timed : create_info, allocator, swapchain);

    if (result != VK_SUCCESS && with_timing) {
        cfx_log("present timing: the swap chain cannot be created with it (%d)", (int)result);
        with_timing = false;
        result = data->CreateSwapchainKHR(device, create_info, allocator, swapchain);
    }

    if (result != VK_SUCCESS) {
        return result;
    }

    /* Without it the swap chain is simply not measured; the application has what it asked for. */
    layer_swapchain* created = calloc(1, sizeof(*created));

    if (created == NULL) {
        return result;
    }

    created->device = device;
    created->handle = *swapchain;
    created->info.state = CFX_SWAPCHAIN_CREATED;
    created->info.width = create_info->imageExtent.width;
    created->info.height = create_info->imageExtent.height;
    created->info.format = (uint32_t)create_info->imageFormat;
    created->info.color_space = (uint32_t)create_info->imageColorSpace;
    created->info.present_mode = (uint32_t)create_info->presentMode;
    created->info.min_image_count = create_info->minImageCount;
    created->info.vendor_id = data->vendor_id;
    created->info.device_id = data->device_id;
    created->info.driver_version = data->driver_version;
    memcpy(created->info.gpu_name, data->gpu_name, sizeof(created->info.gpu_name));

    uint64_t now = now_ns();

    pthread_mutex_lock(&state_lock);

    created->info.swapchain_id = ++last_swapchain_id;

    /* A resize replaces the swap chain; its first frame still follows the old one's last. */
    if (create_info->oldSwapchain != VK_NULL_HANDLE) {
        layer_swapchain* old = find_swapchain(device, create_info->oldSwapchain);

        if (old != NULL) {
            created->previous_start_ns = old->previous_start_ns;
            created->previous_end_ns = old->previous_end_ns;
        }
    }

    cfx_log("swap chain %u created: %ux%u, present mode %u, flags 0x%x", created->info.swapchain_id,
            created->info.width, created->info.height, created->info.present_mode, (unsigned)create_info->flags);

    if (with_timing) {
        cfx_timing_swapchain_created(data, created, stages, now);
    }

    created->next = swapchains;
    swapchains = created;
    cfx_keys_surface_used(create_info->surface);
    cfx_link_send_swapchain(&created->info);
    cfx_link_tick(now);

    pthread_mutex_unlock(&state_lock);
    return result;
}

static VKAPI_ATTR void VKAPI_CALL layer_DestroySwapchainKHR(
    VkDevice device, VkSwapchainKHR swapchain, const VkAllocationCallbacks* allocator) {
    layer_device* data = find_device(DISPATCH_KEY(device));

    if (data == NULL) {
        return;
    }

    if (swapchain != VK_NULL_HANDLE) {
        uint64_t now = now_ns();

        pthread_mutex_lock(&state_lock);

        layer_swapchain* known = find_swapchain(device, swapchain);

        if (known != NULL) {
            forget_swapchain(known, now);
        }

        pthread_mutex_unlock(&state_lock);
    }

    if (data->DestroySwapchainKHR != NULL) {
        data->DestroySwapchainKHR(device, swapchain, allocator);
    }
}

/* VK_EXT/KHR_swapchain_maintenance1: a present mode per swap chain for this one present. */
#define PRESENT_MODE_INFO 1000275003 /* VK_STRUCTURE_TYPE_SWAPCHAIN_PRESENT_MODE_INFO_KHR, and _EXT */
#define MODE_REPORT_INTERVAL_NS 250000000ull

typedef struct {
    VkStructureType sType;
    const void* pNext;
    uint32_t swapchainCount;
    const VkPresentModeKHR* pPresentModes;
} present_mode_info;

static const present_mode_info* present_modes(const VkPresentInfoKHR* present_info) {
    for (const VkBaseInStructure* next = present_info->pNext; next != NULL; next = next->pNext) {
        if ((int)next->sType == PRESENT_MODE_INFO) {
            const present_mode_info* modes = (const present_mode_info*)next;
            return modes->swapchainCount == present_info->swapchainCount && modes->pPresentModes != NULL ? modes : NULL;
        }
    }

    return NULL;
}

/*
 * The mode a swap chain presents in now. A program may choose it with every present instead of when it
 * creates the swap chain - vkd3d-proton does - and the daemon is told of a change at most four times a
 * second, so that a program that changes it all the time does not flood it. Called with state_lock held.
 */
static void note_present_mode(layer_swapchain* swapchain, uint32_t mode, uint64_t now) {
    if (mode != swapchain->info.present_mode) {
        swapchain->info.present_mode = mode;
        swapchain->mode_untold = true;
    }

    if (swapchain->mode_untold && now - swapchain->mode_told_ns >= MODE_REPORT_INTERVAL_NS) {
        swapchain->mode_untold = false;
        swapchain->mode_told_ns = now;
        cfx_log("swap chain %u presents in mode %u now", swapchain->info.swapchain_id, mode);
        cfx_link_send_swapchain(&swapchain->info);
    }
}

static VKAPI_ATTR VkResult VKAPI_CALL layer_QueuePresentKHR(VkQueue queue, const VkPresentInfoKHR* present_info) {
    layer_device* data = find_device(DISPATCH_KEY(queue));

    if (data == NULL || data->QueuePresentKHR == NULL) {
        return VK_ERROR_DEVICE_LOST;
    }

    /* Display times: while frames are wanted, the present goes down with a request for them. */
    const VkPresentInfoKHR* passed = present_info;
    cfx_timing_present timed;

    timed.active = false;

    if (data->timing) {
        pthread_mutex_lock(&state_lock);

        if (cfx_link_streaming() && present_info->swapchainCount <= CFX_TIMING_MAX_SWAPCHAINS) {
            layer_swapchain* presented[CFX_TIMING_MAX_SWAPCHAINS];

            for (uint32_t index = 0; index < present_info->swapchainCount; index++) {
                presented[index] = find_swapchain(data->handle, present_info->pSwapchains[index]);
            }

            passed = cfx_timing_present_begin(data, presented, present_info, &timed);
        }

        pthread_mutex_unlock(&state_lock);
    }

    uint64_t start = now_ns();
    VkResult result = data->QueuePresentKHR(queue, passed);
    bool refused = cfx_timing_present_refused(&timed, result);

    if (refused) {
        /* The driver would not take the request. The application's present is not at fault. */
        timed.active = false;
        start = now_ns();
        result = data->QueuePresentKHR(queue, present_info);
    }

    uint64_t end = now_ns();

    pthread_mutex_lock(&state_lock);

    bool streaming = cfx_link_streaming();
    const present_mode_info* modes = present_modes(present_info);

    for (uint32_t index = 0; index < present_info->swapchainCount; index++) {
        layer_swapchain* swapchain = find_swapchain(data->handle, present_info->pSwapchains[index]);

        if (swapchain == NULL) {
            continue;
        }

        swapchain->frame_number++;

        if (modes != NULL || swapchain->mode_untold) {
            note_present_mode(swapchain, modes != NULL ? (uint32_t)modes->pPresentModes[index] : swapchain->info.present_mode, end);
        }

        if (refused) {
            cfx_timing_refused(swapchain);
        }

        if (streaming && swapchain->previous_start_ns != 0) {
            cfx_frame frame = {
                .frame_number = swapchain->frame_number,
                .present_start_ns = start,
                .present_end_ns = end,
                .previous_start_ns = swapchain->previous_start_ns,
                .previous_end_ns = swapchain->previous_end_ns,
                .swapchain_id = swapchain->info.swapchain_id,
            };
            /* A present that failed is owed no result. */
            uint64_t id = timed.active && result >= 0 ? timed.id[index] : 0;

            cfx_timing_frame(swapchain, &frame, id, end);
        }

        cfx_timing_poll(data, swapchain, streaming, end);
        swapchain->previous_start_ns = start;
        swapchain->previous_end_ns = end;
    }

    cfx_link_tick(end);

    if (cfx_keys_wanted()) {
        cfx_keys_tick(end);
    }

    pthread_mutex_unlock(&state_lock);
    return result;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL layer_GetDeviceProcAddr(VkDevice device, const char* name);

/* The functions this layer puts itself in front of, by the name the loader asks with. */
static PFN_vkVoidFunction intercepted(const char* name, bool device_level_only) {
    static const struct {
        const char* name;
        PFN_vkVoidFunction function;
        bool device_level;
    } functions[] = {
        {"vkCreateInstance", (PFN_vkVoidFunction)layer_CreateInstance, false},
        {"vkDestroyInstance", (PFN_vkVoidFunction)layer_DestroyInstance, false},
        {"vkCreateDevice", (PFN_vkVoidFunction)layer_CreateDevice, false},
        {"vkGetDeviceProcAddr", (PFN_vkVoidFunction)layer_GetDeviceProcAddr, true},
        {"vkDestroyDevice", (PFN_vkVoidFunction)layer_DestroyDevice, true},
        {"vkCreateSwapchainKHR", (PFN_vkVoidFunction)layer_CreateSwapchainKHR, true},
        {"vkDestroySwapchainKHR", (PFN_vkVoidFunction)layer_DestroySwapchainKHR, true},
        {"vkQueuePresentKHR", (PFN_vkVoidFunction)layer_QueuePresentKHR, true},
    };

    for (size_t index = 0; index < sizeof(functions) / sizeof(functions[0]); index++) {
        if ((functions[index].device_level || !device_level_only) && strcmp(name, functions[index].name) == 0) {
            return functions[index].function;
        }
    }

    return NULL;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL layer_GetDeviceProcAddr(VkDevice device, const char* name) {
    PFN_vkVoidFunction own = intercepted(name, true);

    if (own != NULL) {
        return own;
    }

    layer_device* data = device != VK_NULL_HANDLE ? find_device(DISPATCH_KEY(device)) : NULL;
    return data != NULL ? data->GetDeviceProcAddr(device, name) : NULL;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL layer_GetInstanceProcAddr(VkInstance instance, const char* name) {
    if (strcmp(name, "vkGetInstanceProcAddr") == 0) {
        return (PFN_vkVoidFunction)layer_GetInstanceProcAddr;
    }

    PFN_vkVoidFunction own = intercepted(name, false);

    if (own != NULL) {
        return own;
    }

    layer_instance* data = instance != VK_NULL_HANDLE ? find_instance(DISPATCH_KEY(instance)) : NULL;

    if (data == NULL) {
        return NULL;
    }

    own = surface_function(data, name);
    return own != NULL ? own : data->GetInstanceProcAddr(instance, name);
}

/* The Vulkan loader unloads a layer with the last instance that used it, and loads it again with
 * the next one. A socket left open would stay with the process, and with the daemon, for good. */
__attribute__((destructor)) static void layer_unload(void) {
    pthread_mutex_lock(&state_lock);
    cfx_keys_close();
    cfx_link_close();
    pthread_mutex_unlock(&state_lock);
}

CFX_EXPORT VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface* version) {
    if (version == NULL || version->sType != LAYER_NEGOTIATE_INTERFACE_STRUCT
        || version->loaderLayerInterfaceVersion < 2) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }

    version->loaderLayerInterfaceVersion = 2;
    version->pfnGetInstanceProcAddr = layer_GetInstanceProcAddr;
    version->pfnGetDeviceProcAddr = layer_GetDeviceProcAddr;
    version->pfnGetPhysicalDeviceProcAddr = NULL;
    return VK_SUCCESS;
}
