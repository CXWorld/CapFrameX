/*
 * The capture layer as the Vulkan loader drives it, with a driver and a daemon played here: which
 * present mode a swap chain is announced with when the program chooses it with every present
 * (VK_EXT_swapchain_maintenance1), as vkd3d-proton does.
 *
 *   cfx-layer-present-mode-test <libcapframex_layer.so>
 */
#define _GNU_SOURCE
#include <dlfcn.h>
#include <poll.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/un.h>
#include <time.h>
#include <unistd.h>

#include <vulkan/vk_layer.h>
#include <vulkan/vulkan.h>

#include "capframex_protocol.h"
#include "check.h"

/* Dispatchable handles start with the loader's dispatch pointer; the layer finds its objects by it. */
typedef struct {
    void* dispatch;
} handle;

static void* instance_table = &instance_table;
static void* device_table = &device_table;
static handle instance = {&instance_table}, physical = {&instance_table}, device = {&device_table}, queue = {&device_table};
static int presents_down;
static VkPresentModeKHR last_mode_down;

static VKAPI_ATTR VkResult VKAPI_CALL driver_CreateInstance(const VkInstanceCreateInfo* info, const VkAllocationCallbacks* allocator,
                                                            VkInstance* created) {
    (void)info;
    (void)allocator;
    *created = (VkInstance)&instance;
    return VK_SUCCESS;
}

static VKAPI_ATTR void VKAPI_CALL driver_DestroyInstance(VkInstance destroyed, const VkAllocationCallbacks* allocator) {
    (void)destroyed;
    (void)allocator;
}

static VKAPI_ATTR void VKAPI_CALL driver_GetPhysicalDeviceProperties(VkPhysicalDevice gpu, VkPhysicalDeviceProperties* properties) {
    (void)gpu;
    memset(properties, 0, sizeof(*properties));
    properties->vendorID = 0x1002;
    strcpy(properties->deviceName, "a played GPU");
}

static VKAPI_ATTR VkResult VKAPI_CALL driver_CreateDevice(VkPhysicalDevice gpu, const VkDeviceCreateInfo* info,
                                                          const VkAllocationCallbacks* allocator, VkDevice* created) {
    (void)gpu;
    (void)info;
    (void)allocator;
    *created = (VkDevice)&device;
    return VK_SUCCESS;
}

static VKAPI_ATTR void VKAPI_CALL driver_DestroyDevice(VkDevice destroyed, const VkAllocationCallbacks* allocator) {
    (void)destroyed;
    (void)allocator;
}

static VKAPI_ATTR VkResult VKAPI_CALL driver_CreateSwapchainKHR(VkDevice on, const VkSwapchainCreateInfoKHR* info,
                                                                const VkAllocationCallbacks* allocator, VkSwapchainKHR* created) {
    (void)on;
    (void)info;
    (void)allocator;
    *created = (VkSwapchainKHR)(uintptr_t)0x5c;
    return VK_SUCCESS;
}

static VKAPI_ATTR void VKAPI_CALL driver_DestroySwapchainKHR(VkDevice on, VkSwapchainKHR destroyed, const VkAllocationCallbacks* allocator) {
    (void)on;
    (void)destroyed;
    (void)allocator;
}

static VKAPI_ATTR VkResult VKAPI_CALL driver_QueuePresentKHR(VkQueue on, const VkPresentInfoKHR* info) {
    (void)on;
    presents_down++;

    for (const VkBaseInStructure* next = info->pNext; next != NULL; next = next->pNext) {
        if ((int)next->sType == 1000275003) {
            last_mode_down = ((const VkSwapchainPresentModeInfoEXT*)(const void*)next)->pPresentModes[0];
        }
    }

    return VK_SUCCESS;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL driver_GetDeviceProcAddr(VkDevice on, const char* name) {
    (void)on;
    static const struct {
        const char* name;
        PFN_vkVoidFunction function;
    } functions[] = {
        {"vkDestroyDevice", (PFN_vkVoidFunction)driver_DestroyDevice},
        {"vkCreateSwapchainKHR", (PFN_vkVoidFunction)driver_CreateSwapchainKHR},
        {"vkDestroySwapchainKHR", (PFN_vkVoidFunction)driver_DestroySwapchainKHR},
        {"vkQueuePresentKHR", (PFN_vkVoidFunction)driver_QueuePresentKHR},
    };

    for (size_t index = 0; index < sizeof(functions) / sizeof(functions[0]); index++) {
        if (strcmp(name, functions[index].name) == 0) {
            return functions[index].function;
        }
    }

    return NULL;
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL driver_GetInstanceProcAddr(VkInstance on, const char* name) {
    (void)on;
    if (strcmp(name, "vkCreateInstance") == 0) return (PFN_vkVoidFunction)driver_CreateInstance;
    if (strcmp(name, "vkDestroyInstance") == 0) return (PFN_vkVoidFunction)driver_DestroyInstance;
    if (strcmp(name, "vkGetPhysicalDeviceProperties") == 0) return (PFN_vkVoidFunction)driver_GetPhysicalDeviceProperties;
    if (strcmp(name, "vkCreateDevice") == 0) return (PFN_vkVoidFunction)driver_CreateDevice;
    return driver_GetDeviceProcAddr(NULL, name);
}

/* ---- the daemon ---- */

static int listener = -1, daemon_side = -1;

/* The next message of the layer of this type, within the time; its payload size, or -1. */
static int receive(uint32_t type, void* payload, size_t size, int milliseconds) {
    for (;;) {
        struct pollfd ready = {.fd = daemon_side, .events = POLLIN};

        if (poll(&ready, 1, milliseconds) <= 0) {
            return -1;
        }

        uint8_t message[CFX_MAX_LAYER_MESSAGE];
        ssize_t got = recv(daemon_side, message, sizeof(message), 0);
        cfx_message_header header;

        if (got < (ssize_t)sizeof(header)) {
            return -1;
        }

        memcpy(&header, message, sizeof(header));

        if (header.type == type) {
            memcpy(payload, message + sizeof(header), header.payload_size < size ? header.payload_size : size);
            return (int)header.payload_size;
        }
    }
}

static void tell(uint32_t type, const void* payload, uint32_t size) {
    uint8_t message[64];
    cfx_message_header header = {.type = type, .payload_size = size};

    memcpy(message, &header, sizeof(header));
    memcpy(message + sizeof(header), payload, size);
    CHECK(send(daemon_side, message, sizeof(header) + size, 0) == (ssize_t)(sizeof(header) + size));
}

static void sleep_ms(int milliseconds) {
    struct timespec wait = {.tv_sec = milliseconds / 1000, .tv_nsec = (long)(milliseconds % 1000) * 1000000};
    nanosleep(&wait, NULL);
}

/* ---- the program ---- */

static PFN_vkQueuePresentKHR present_through;
static VkSwapchainKHR swapchain;

static void present(const VkPresentModeKHR* mode, uint32_t count) {
    VkSwapchainPresentModeInfoEXT modes = {.sType = 1000275003, .swapchainCount = count, .pPresentModes = mode};
    VkPresentInfoKHR info = {.sType = VK_STRUCTURE_TYPE_PRESENT_INFO_KHR, .pNext = mode != NULL ? &modes : NULL,
                             .swapchainCount = 1, .pSwapchains = &swapchain};

    CHECK(present_through((VkQueue)&queue, &info) == VK_SUCCESS);
}

/* The mode of the swap chain message the daemon gets after a present; -1 for none. */
static int announced_after(const VkPresentModeKHR* mode, uint32_t count) {
    cfx_layer_swapchain told;

    present(mode, count);
    return receive(CFX_MSG_LAYER_SWAPCHAIN, &told, sizeof(told), 60) == (int)sizeof(told) ? (int)told.present_mode : -1;
}

int main(int argc, char** argv) {
    char directory[] = "/tmp/cfx-layer-test-XXXXXX";
    struct sockaddr_un address = {.sun_family = AF_UNIX};

    if (argc != 2 || mkdtemp(directory) == NULL) {
        return 2;
    }

    setenv(CFX_SOCKET_DIRECTORY_ENV, directory, 1);
    snprintf(address.sun_path, sizeof(address.sun_path), "%s/%s", directory, CFX_LAYER_SOCKET_NAME);
    listener = socket(AF_UNIX, SOCK_SEQPACKET, 0);
    CHECK(bind(listener, (struct sockaddr*)&address, sizeof(address)) == 0 && listen(listener, 4) == 0);

    void* layer = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);

    if (layer == NULL) {
        fprintf(stderr, "%s\n", dlerror());
        return 1;
    }

    PFN_vkNegotiateLoaderLayerInterfaceVersion negotiate;
    *(void**)&negotiate = dlsym(layer, "vkNegotiateLoaderLayerInterfaceVersion");
    VkNegotiateLayerInterface interface = {.sType = LAYER_NEGOTIATE_INTERFACE_STRUCT, .loaderLayerInterfaceVersion = 2};
    CHECK(negotiate(&interface) == VK_SUCCESS);

    VkLayerInstanceLink instance_link = {.pfnNextGetInstanceProcAddr = driver_GetInstanceProcAddr};
    VkLayerInstanceCreateInfo instance_chain = {.sType = VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO, .function = VK_LAYER_LINK_INFO};
    instance_chain.u.pLayerInfo = &instance_link;
    VkInstanceCreateInfo instance_info = {.sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO, .pNext = &instance_chain};
    VkInstance created_instance;
    PFN_vkCreateInstance create_instance = (PFN_vkCreateInstance)interface.pfnGetInstanceProcAddr(NULL, "vkCreateInstance");
    CHECK(create_instance(&instance_info, NULL, &created_instance) == VK_SUCCESS);

    VkLayerDeviceLink device_link = {.pfnNextGetInstanceProcAddr = driver_GetInstanceProcAddr,
                                     .pfnNextGetDeviceProcAddr = driver_GetDeviceProcAddr};
    VkLayerDeviceCreateInfo device_chain = {.sType = VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO, .function = VK_LAYER_LINK_INFO};
    device_chain.u.pLayerInfo = &device_link;
    VkDeviceCreateInfo device_info = {.sType = VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO, .pNext = &device_chain};
    VkDevice created_device;
    PFN_vkCreateDevice create_device = (PFN_vkCreateDevice)interface.pfnGetInstanceProcAddr(created_instance, "vkCreateDevice");
    CHECK(create_device((VkPhysicalDevice)&physical, &device_info, NULL, &created_device) == VK_SUCCESS);

    PFN_vkCreateSwapchainKHR create_swapchain =
        (PFN_vkCreateSwapchainKHR)interface.pfnGetDeviceProcAddr(created_device, "vkCreateSwapchainKHR");
    present_through = (PFN_vkQueuePresentKHR)interface.pfnGetDeviceProcAddr(created_device, "vkQueuePresentKHR");
    VkSwapchainCreateInfoKHR swapchain_info = {.sType = VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR,
                                               .imageExtent = {640, 480}, .presentMode = VK_PRESENT_MODE_FIFO_KHR};
    CHECK(create_swapchain(created_device, &swapchain_info, NULL, &swapchain) == VK_SUCCESS);

    /* The layer connected when the swap chain was made, and says hello and which one it has. */
    struct pollfd incoming = {.fd = listener, .events = POLLIN};
    CHECK(poll(&incoming, 1, 2000) == 1);
    daemon_side = accept(listener, NULL, NULL);
    cfx_layer_hello hello;
    cfx_layer_swapchain told;
    CHECK(receive(CFX_MSG_LAYER_HELLO, &hello, sizeof(hello), 1000) == (int)sizeof(hello));
    CHECK(receive(CFX_MSG_LAYER_SWAPCHAIN, &told, sizeof(told), 1000) == (int)sizeof(told));
    CHECK(told.present_mode == VK_PRESENT_MODE_FIFO_KHR);
    cfx_welcome welcome = {.protocol_version = CFX_PROTOCOL_VERSION, .accepted = 1};
    tell(CFX_MSG_LAYER_WELCOME, &welcome, sizeof(welcome));
    sleep_ms(60);

    const VkPresentModeKHR immediate = VK_PRESENT_MODE_IMMEDIATE_KHR, fifo = VK_PRESENT_MODE_FIFO_KHR, mailbox = VK_PRESENT_MODE_MAILBOX_KHR;

    CHECK(announced_after(NULL, 0) == -1);
    CHECK(announced_after(&fifo, 1) == -1);          /* what it was made with */
    CHECK(announced_after(&immediate, 1) == VK_PRESENT_MODE_IMMEDIATE_KHR);
    CHECK(last_mode_down == VK_PRESENT_MODE_IMMEDIATE_KHR); /* the driver gets what the program asked for */
    CHECK(announced_after(&immediate, 1) == -1);     /* no news */
    CHECK(announced_after(&mailbox, 1) == -1);       /* too soon after the last */
    CHECK(announced_after(&immediate, 1) == -1);
    CHECK(announced_after(&mailbox, 1) == -1);
    sleep_ms(260);
    CHECK(announced_after(NULL, 0) == VK_PRESENT_MODE_MAILBOX_KHR); /* the latest, once it may be said */
    CHECK(announced_after(&immediate, 2) == -1);     /* a list that is not one per swap chain is no list */
    CHECK(presents_down == 9);

    unlink(address.sun_path);
    rmdir(directory);
    return failures == 0 ? 0 : 1;
}
