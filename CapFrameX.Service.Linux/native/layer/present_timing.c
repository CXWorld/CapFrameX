#define _GNU_SOURCE
#include "present_timing.h"

#include <stdlib.h>
#include <string.h>

#ifndef CFX_HAVE_PRESENT_TIMING

/* Built against Vulkan headers that do not know the extension: the switch does nothing. */

bool cfx_timing_requested(void) {
    return false;
}

uint32_t cfx_timing_instance_extensions(const VkInstanceCreateInfo* info, const char* add[2]) {
    (void)info;
    (void)add;
    return 0;
}

cfx_timing_device_plan cfx_timing_device_request_for(const layer_instance* instance, VkPhysicalDevice physical_device,
                                                     const VkDeviceCreateInfo* original,
                                                     cfx_timing_device_request* request) {
    (void)instance;
    (void)physical_device;
    (void)original;
    (void)request;
    return CFX_TIMING_DEVICE_WITHOUT;
}

void cfx_timing_device_created(layer_device* device, const layer_instance* instance, PFN_vkGetDeviceProcAddr gdpa) {
    (void)device;
    (void)instance;
    (void)gdpa;
}

bool cfx_timing_swapchain_request_for(const layer_device* device, const VkSwapchainCreateInfoKHR* original,
                                      VkSwapchainCreateInfoKHR* modified, uint32_t* stages) {
    (void)device;
    (void)original;
    (void)modified;
    (void)stages;
    return false;
}

void cfx_timing_swapchain_created(const layer_device* device, layer_swapchain* swapchain, uint32_t stages, uint64_t now_ns) {
    (void)device;
    (void)swapchain;
    (void)stages;
    (void)now_ns;
}

void cfx_timing_swapchain_destroyed(layer_swapchain* swapchain, uint64_t now_ns) {
    (void)swapchain;
    (void)now_ns;
}

const VkPresentInfoKHR* cfx_timing_present_begin(const layer_device* device, layer_swapchain* const* swapchains,
                                                 const VkPresentInfoKHR* original, cfx_timing_present* present) {
    (void)device;
    (void)swapchains;
    present->active = false;
    return original;
}

bool cfx_timing_present_refused(const cfx_timing_present* present, VkResult result) {
    (void)present;
    (void)result;
    return false;
}

void cfx_timing_refused(layer_swapchain* swapchain) {
    (void)swapchain;
}

void cfx_timing_frame(layer_swapchain* swapchain, const cfx_frame* frame, uint64_t id, uint64_t now_ns) {
    (void)swapchain;
    (void)id;
    cfx_link_add_frame(frame, now_ns);
}

void cfx_timing_poll(const layer_device* device, layer_swapchain* swapchain, bool streaming, uint64_t now_ns) {
    (void)device;
    (void)swapchain;
    (void)streaming;
    (void)now_ns;
}

#else

#define RESULT_SLOTS 128u                        /* results the driver keeps for a swap chain */
#define QUERY_LIMIT 96u                          /* presents it may owe a result for before the layer stops asking:
                                                    well below its slots, so that a present is never refused */
#define WAITING_FRAMES 256u                      /* frames held back for their display time */
#define RESULTS_PER_CALL 8u
#define STAGE_COUNT 4
#define MAX_WAIT_NS 1000000000ull                /* a frame waits a second for its display time, not longer */
#define CALIBRATION_INTERVAL_NS 2000000000ull
#define LOG_INTERVAL_NS 5000000000ull
#define TOLERANCE_NS 2000000ull                  /* how far a result may lie before its present: clocks are compared */
#define HORIZON_NS 5000000000ull                 /* and how far after it */

typedef struct {
    cfx_frame frame;
    uint64_t id;       /* the present id its result carries; 0: the driver was not asked */
    uint64_t since_ns;
    bool resolved;
} waiting_frame;

struct cfx_timing {
    VkPresentStageFlagsEXT stages;          /* asked with every present */
    VkPresentStageFlagsEXT displayed_stage; /* the one that counts as "on the screen" */
    VkTimeDomainKHR domain;
    uint64_t domain_id;
    bool calibrated;
    int64_t offset_ns[STAGE_COUNT];         /* CLOCK_MONOTONIC minus the domain's clock, per stage */
    uint64_t calibrated_ns;
    bool refused;                           /* the driver refused a request once: it is not asked again */
    uint64_t last_id;                       /* the layer's own present ids */
    bool application_ids;                   /* the application numbers its presents itself */
    uint32_t outstanding;                   /* presents the driver still owes a result for */
    uint32_t head;
    uint32_t count;
    waiting_frame waiting[WAITING_FRAMES];

    /* For the debug log. */
    uint64_t asked;
    uint64_t answered;
    uint64_t displayed;
    uint64_t implausible;
    uint64_t unmatched;
    uint64_t latency_sum_ns;
    uint64_t logged_ns;
};

static int requested = -1;

bool cfx_timing_requested(void) {
    if (requested < 0) {
        const char* value = getenv("CAPFRAMEX_LAYER_PRESENT_TIMING");
        requested = value != NULL && value[0] != '\0' && value[0] != '0';
    }

    return requested != 0;
}

static bool named(const char* const* names, uint32_t count, const char* name) {
    for (uint32_t index = 0; index < count; index++) {
        if (names[index] != NULL && strcmp(names[index], name) == 0) {
            return true;
        }
    }

    return false;
}

/* The structure of a type in a pNext chain, or NULL. */
static const void* chained(const void* chain, VkStructureType type) {
    for (const VkBaseInStructure* item = chain; item != NULL; item = item->pNext) {
        if (item->sType == type) {
            return item;
        }
    }

    return NULL;
}

uint32_t cfx_timing_instance_extensions(const VkInstanceCreateInfo* info, const char* add[2]) {
    uint32_t count = 0;

    if (!cfx_timing_requested()) {
        return 0;
    }

    /* The surface query the extension's capabilities are read through. */
    if (!named(info->ppEnabledExtensionNames, info->enabledExtensionCount,
               VK_KHR_GET_SURFACE_CAPABILITIES_2_EXTENSION_NAME)) {
        add[count++] = VK_KHR_GET_SURFACE_CAPABILITIES_2_EXTENSION_NAME;
    }

    /* What VK_KHR_calibrated_timestamps asks of an instance older than Vulkan 1.1. */
    bool before_1_1 = info->pApplicationInfo == NULL || info->pApplicationInfo->apiVersion < VK_API_VERSION_1_1;

    if (before_1_1 && !named(info->ppEnabledExtensionNames, info->enabledExtensionCount,
                             VK_KHR_GET_PHYSICAL_DEVICE_PROPERTIES_2_EXTENSION_NAME)) {
        add[count++] = VK_KHR_GET_PHYSICAL_DEVICE_PROPERTIES_2_EXTENSION_NAME;
    }

    return count;
}

cfx_timing_device_plan cfx_timing_device_request_for(const layer_instance* instance, VkPhysicalDevice physical_device,
                                                     const VkDeviceCreateInfo* original,
                                                     cfx_timing_device_request* request) {
    static const char* const needed[] = {
        VK_EXT_PRESENT_TIMING_EXTENSION_NAME,
        VK_KHR_PRESENT_ID_2_EXTENSION_NAME,
        VK_KHR_CALIBRATED_TIMESTAMPS_EXTENSION_NAME,
    };
    enum { NEEDED = sizeof(needed) / sizeof(needed[0]) };

    if (!cfx_timing_requested()) {
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    if (instance->GetPhysicalDeviceSurfaceCapabilities2KHR == NULL
        || instance->EnumerateDeviceExtensionProperties == NULL) {
        cfx_log("present timing: the instance lacks the surface query it needs");
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    /* A device that presents nothing has no display times. */
    if (!named(original->ppEnabledExtensionNames, original->enabledExtensionCount, VK_KHR_SWAPCHAIN_EXTENSION_NAME)) {
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    const VkPhysicalDevicePresentTimingFeaturesEXT* own_timing =
        chained(original->pNext, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_TIMING_FEATURES_EXT);
    const VkPhysicalDevicePresentId2FeaturesKHR* own_ids =
        chained(original->pNext, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_ID_2_FEATURES_KHR);

    /* An application that enables the extension itself - vkd3d-proton does - has a device the
     * layer can use as it is, if everything the layer needs is switched on. Which swap chain it
     * then uses for its own timing is seen when it creates one. */
    if (named(original->ppEnabledExtensionNames, original->enabledExtensionCount, VK_EXT_PRESENT_TIMING_EXTENSION_NAME)
        || own_timing != NULL) {
        bool complete = own_timing != NULL && own_timing->presentTiming && own_ids != NULL && own_ids->presentId2;

        for (int index = 0; complete && index < NEEDED; index++) {
            complete = named(original->ppEnabledExtensionNames, original->enabledExtensionCount, needed[index]);
        }

        cfx_log("present timing: the application enables VK_EXT_present_timing itself; %s",
                complete ? "the layer uses its device as it is"
                         : "not everything the layer needs is on with it, so the layer stays out");
        return complete ? CFX_TIMING_DEVICE_AS_IT_IS : CFX_TIMING_DEVICE_WITHOUT;
    }

    /* Present ids it may well use itself; then it has to have switched them on. */
    if (own_ids != NULL && !own_ids->presentId2) {
        cfx_log("present timing: the application keeps present ids switched off; the layer stays out");
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    uint32_t available_count = 0;

    if (instance->EnumerateDeviceExtensionProperties(physical_device, NULL, &available_count, NULL) != VK_SUCCESS
        || available_count == 0) {
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    VkExtensionProperties* available = malloc(available_count * sizeof(*available));

    if (available == NULL) {
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    VkResult listed = instance->EnumerateDeviceExtensionProperties(physical_device, NULL, &available_count, available);
    bool offered = listed == VK_SUCCESS || listed == VK_INCOMPLETE;

    for (int index = 0; offered && index < NEEDED; index++) {
        bool found = false;

        for (uint32_t other = 0; other < available_count && !found; other++) {
            found = strcmp(available[other].extensionName, needed[index]) == 0;
        }

        offered = found;
    }

    free(available);

    if (!offered) {
        cfx_log("present timing: this device does not offer VK_EXT_present_timing with what it builds on");
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    request->extensions = malloc((original->enabledExtensionCount + NEEDED) * sizeof(*request->extensions));

    if (request->extensions == NULL) {
        return CFX_TIMING_DEVICE_WITHOUT;
    }

    uint32_t count = original->enabledExtensionCount;

    if (count > 0) {
        memcpy(request->extensions, original->ppEnabledExtensionNames, count * sizeof(*request->extensions));
    }

    for (int index = 0; index < NEEDED; index++) {
        if (!named(original->ppEnabledExtensionNames, original->enabledExtensionCount, needed[index])) {
            request->extensions[count++] = needed[index];
        }
    }

    /* The layer's features go in front of the application's chain, which stays as it is. */
    request->id_features = (VkPhysicalDevicePresentId2FeaturesKHR){
        .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_ID_2_FEATURES_KHR,
        .pNext = (void*)original->pNext,
        .presentId2 = VK_TRUE,
    };
    request->timing_features = (VkPhysicalDevicePresentTimingFeaturesEXT){
        .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_TIMING_FEATURES_EXT,
        .pNext = own_ids != NULL ? (void*)original->pNext : (void*)&request->id_features,
        .presentTiming = VK_TRUE,
    };
    request->info = *original;
    request->info.pNext = &request->timing_features;
    request->info.enabledExtensionCount = count;
    request->info.ppEnabledExtensionNames = request->extensions;
    return CFX_TIMING_DEVICE_EXTENDED;
}

void cfx_timing_device_created(layer_device* device, const layer_instance* instance, PFN_vkGetDeviceProcAddr gdpa) {
    device->GetPhysicalDeviceSurfaceCapabilities2KHR = instance->GetPhysicalDeviceSurfaceCapabilities2KHR;
    device->SetSwapchainPresentTimingQueueSizeEXT =
        (PFN_vkSetSwapchainPresentTimingQueueSizeEXT)gdpa(device->handle, "vkSetSwapchainPresentTimingQueueSizeEXT");
    device->GetSwapchainTimeDomainPropertiesEXT =
        (PFN_vkGetSwapchainTimeDomainPropertiesEXT)gdpa(device->handle, "vkGetSwapchainTimeDomainPropertiesEXT");
    device->GetSwapchainTimingPropertiesEXT =
        (PFN_vkGetSwapchainTimingPropertiesEXT)gdpa(device->handle, "vkGetSwapchainTimingPropertiesEXT");
    device->GetPastPresentationTimingEXT =
        (PFN_vkGetPastPresentationTimingEXT)gdpa(device->handle, "vkGetPastPresentationTimingEXT");
    device->GetCalibratedTimestampsKHR =
        (PFN_vkGetCalibratedTimestampsKHR)gdpa(device->handle, "vkGetCalibratedTimestampsKHR");
    device->timing = device->GetPhysicalDeviceSurfaceCapabilities2KHR != NULL
                     && device->SetSwapchainPresentTimingQueueSizeEXT != NULL
                     && device->GetSwapchainTimeDomainPropertiesEXT != NULL
                     && device->GetPastPresentationTimingEXT != NULL && device->GetCalibratedTimestampsKHR != NULL;
    cfx_log("present timing: %s on %s", device->timing ? "enabled" : "enabled, but its functions are missing",
            device->gpu_name);
}

bool cfx_timing_swapchain_request_for(const layer_device* device, const VkSwapchainCreateInfoKHR* original,
                                      VkSwapchainCreateInfoKHR* modified, uint32_t* stages) {
    if (!device->timing) {
        return false;
    }

    /* A swap chain the application created for its own timing is not the layer's to read. */
    if (original->flags & VK_SWAPCHAIN_CREATE_PRESENT_TIMING_BIT_EXT) {
        return false;
    }

    VkPhysicalDeviceSurfaceInfo2KHR surface = {
        .sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SURFACE_INFO_2_KHR,
        .surface = original->surface,
    };
    VkSurfaceCapabilitiesPresentId2KHR ids = {.sType = VK_STRUCTURE_TYPE_SURFACE_CAPABILITIES_PRESENT_ID_2_KHR};
    VkPresentTimingSurfaceCapabilitiesEXT timing = {
        .sType = VK_STRUCTURE_TYPE_PRESENT_TIMING_SURFACE_CAPABILITIES_EXT,
        .pNext = &ids,
    };
    VkSurfaceCapabilities2KHR capabilities = {
        .sType = VK_STRUCTURE_TYPE_SURFACE_CAPABILITIES_2_KHR,
        .pNext = &timing,
    };
    VkResult result =
        device->GetPhysicalDeviceSurfaceCapabilities2KHR(device->physical_device, &surface, &capabilities);

    cfx_log("present timing: surface says result %d, supported %u, stages 0x%x, at absolute time %u, "
            "at relative time %u, present ids %u",
            (int)result, timing.presentTimingSupported, timing.presentStageQueries,
            timing.presentAtAbsoluteTimeSupported, timing.presentAtRelativeTimeSupported, ids.presentId2Supported);

    if (result != VK_SUCCESS || !timing.presentTimingSupported || !ids.presentId2Supported) {
        return false;
    }

    /* "Visible" where the display tells, else "out": when the image left for it. */
    VkPresentStageFlagsEXT displayed =
        timing.presentStageQueries & VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_VISIBLE_BIT_EXT
            ? VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_VISIBLE_BIT_EXT
            : timing.presentStageQueries & VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_OUT_BIT_EXT;

    if (displayed == 0) {
        return false;
    }

    *stages = displayed | (timing.presentStageQueries & VK_PRESENT_STAGE_QUEUE_OPERATIONS_END_BIT_EXT);
    *modified = *original;
    modified->flags |= VK_SWAPCHAIN_CREATE_PRESENT_TIMING_BIT_EXT | VK_SWAPCHAIN_CREATE_PRESENT_ID_2_BIT_KHR;
    return true;
}

static int stage_index(VkPresentStageFlagsEXT stage) {
    int index = __builtin_ctz(stage);
    return index < STAGE_COUNT ? index : 0;
}

/* The difference between CLOCK_MONOTONIC and the clock one stage's times are in. */
static bool calibrate_stage(const layer_device* device, VkSwapchainKHR swapchain, const struct cfx_timing* timing,
                            VkPresentStageFlagsEXT stage, int64_t* offset_ns) {
    VkSwapchainCalibratedTimestampInfoEXT local = {
        .sType = VK_STRUCTURE_TYPE_SWAPCHAIN_CALIBRATED_TIMESTAMP_INFO_EXT,
        .swapchain = swapchain,
        .presentStage = stage,
        .timeDomainId = timing->domain_id,
    };
    VkCalibratedTimestampInfoKHR clocks[2] = {
        {.sType = VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, .pNext = &local, .timeDomain = timing->domain},
        {.sType = VK_STRUCTURE_TYPE_CALIBRATED_TIMESTAMP_INFO_KHR, .timeDomain = VK_TIME_DOMAIN_CLOCK_MONOTONIC_KHR},
    };
    uint64_t stamps[2] = {0, 0};
    uint64_t deviation = 0;

    if (device->GetCalibratedTimestampsKHR(device->handle, 2, clocks, stamps, &deviation) != VK_SUCCESS) {
        return false;
    }

    *offset_ns = (int64_t)(stamps[1] - stamps[0]);
    return true;
}

static void calibrate(const layer_device* device, VkSwapchainKHR swapchain, struct cfx_timing* timing, uint64_t now) {
    bool known = true;

    if (timing->domain == VK_TIME_DOMAIN_PRESENT_STAGE_LOCAL_EXT) {
        /* Every stage on a clock of its own. */
        for (int index = 0; index < STAGE_COUNT; index++) {
            VkPresentStageFlagsEXT stage = 1u << index;

            if (timing->stages & stage) {
                known = calibrate_stage(device, swapchain, timing, stage, &timing->offset_ns[index]) && known;
            }
        }
    } else {
        int64_t offset = 0;

        known = calibrate_stage(device, swapchain, timing, 0, &offset);

        for (int index = 0; index < STAGE_COUNT; index++) {
            timing->offset_ns[index] = offset;
        }
    }

    if (known != timing->calibrated || timing->calibrated_ns == 0) {
        cfx_log("present timing: time domain %d (id %llu) %s CLOCK_MONOTONIC, offset %lld ns", (int)timing->domain,
                (unsigned long long)timing->domain_id, known ? "calibrated against" : "cannot be compared with",
                (long long)timing->offset_ns[stage_index(timing->displayed_stage)]);
    }

    timing->calibrated = known;
    timing->calibrated_ns = now;
}

void cfx_timing_swapchain_created(const layer_device* device, layer_swapchain* swapchain, uint32_t stages, uint64_t now) {
    VkResult sized = device->SetSwapchainPresentTimingQueueSizeEXT(device->handle, swapchain->handle, RESULT_SLOTS);

    if (sized != VK_SUCCESS) {
        cfx_log("present timing: the driver gives swap chain %u no result queue (%d)", swapchain->info.swapchain_id,
                (int)sized);
        return;
    }

    VkTimeDomainKHR kinds[8];
    uint64_t ids[8];
    uint64_t counter = 0;
    VkSwapchainTimeDomainPropertiesEXT domains = {
        .sType = VK_STRUCTURE_TYPE_SWAPCHAIN_TIME_DOMAIN_PROPERTIES_EXT,
        .timeDomainCount = 8,
        .pTimeDomains = kinds,
        .pTimeDomainIds = ids,
    };
    VkResult listed =
        device->GetSwapchainTimeDomainPropertiesEXT(device->handle, swapchain->handle, &domains, &counter);

    if ((listed != VK_SUCCESS && listed != VK_INCOMPLETE) || domains.timeDomainCount == 0) {
        cfx_log("present timing: swap chain %u names no time domain (%d)", swapchain->info.swapchain_id, (int)listed);
        return;
    }

    struct cfx_timing* timing = calloc(1, sizeof(*timing));

    if (timing == NULL) {
        return;
    }

    /* One clock for the whole swap chain where there is one; else one per stage. */
    uint32_t chosen = 0;

    for (uint32_t index = 0; index < domains.timeDomainCount; index++) {
        if (kinds[index] == VK_TIME_DOMAIN_SWAPCHAIN_LOCAL_EXT) {
            chosen = index;
            break;
        }
    }

    timing->stages = stages;
    timing->displayed_stage = stages & VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_VISIBLE_BIT_EXT
                                  ? VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_VISIBLE_BIT_EXT
                                  : VK_PRESENT_STAGE_IMAGE_FIRST_PIXEL_OUT_BIT_EXT;
    timing->domain = kinds[chosen];
    timing->domain_id = ids[chosen];
    timing->logged_ns = now;
    cfx_log("present timing: swap chain %u asks for stages 0x%x, %u time domain(s), using domain %d (id %llu)",
            swapchain->info.swapchain_id, stages, domains.timeDomainCount, (int)timing->domain,
            (unsigned long long)timing->domain_id);
    calibrate(device, swapchain->handle, timing, now);
    swapchain->timing = timing;
}

/* Sends the oldest waiting frame as it is and takes it off the list. */
static void release_oldest(struct cfx_timing* timing, uint64_t now) {
    waiting_frame* oldest = &timing->waiting[timing->head];

    cfx_link_add_frame(&oldest->frame, now);
    timing->head = (timing->head + 1) % WAITING_FRAMES;
    timing->count--;
}

/* Sends every frame that is complete, or has waited long enough, oldest first: frames stay in order. */
static void release_ready(struct cfx_timing* timing, uint64_t now) {
    while (timing->count > 0) {
        const waiting_frame* oldest = &timing->waiting[timing->head];

        if (oldest->id != 0 && !oldest->resolved && now - oldest->since_ns < MAX_WAIT_NS) {
            return;
        }

        release_oldest(timing, now);
    }
}

void cfx_timing_swapchain_destroyed(layer_swapchain* swapchain, uint64_t now) {
    struct cfx_timing* timing = swapchain->timing;

    if (timing == NULL) {
        return;
    }

    while (timing->count > 0) {
        release_oldest(timing, now);
    }

    cfx_log("present timing: swap chain %u done: asked %llu, answered %llu, with a display time %llu, "
            "implausible %llu, unmatched %llu",
            swapchain->info.swapchain_id, (unsigned long long)timing->asked, (unsigned long long)timing->answered,
            (unsigned long long)timing->displayed, (unsigned long long)timing->implausible,
            (unsigned long long)timing->unmatched);
    free(timing);
    swapchain->timing = NULL;
}

const VkPresentInfoKHR* cfx_timing_present_begin(const layer_device* device, layer_swapchain* const* swapchains,
                                                 const VkPresentInfoKHR* original, cfx_timing_present* present) {
    uint32_t count = original->swapchainCount;

    present->active = false;
    memset(present->id, 0, sizeof(present->id));

    if (!device->timing || count == 0 || count > CFX_TIMING_MAX_SWAPCHAINS) {
        return original;
    }

    /* A present that carries the application's own request is the application's. */
    if (chained(original->pNext, VK_STRUCTURE_TYPE_PRESENT_TIMINGS_INFO_EXT) != NULL) {
        return original;
    }

    /* One request structure covers every swap chain of the present, so all of them have to be ready for it. */
    for (uint32_t index = 0; index < count; index++) {
        if (swapchains[index] == NULL || swapchains[index]->timing == NULL) {
            return original;
        }
    }

    const VkPresentId2KHR* own_ids = chained(original->pNext, VK_STRUCTURE_TYPE_PRESENT_ID_2_KHR);
    bool any = false;

    for (uint32_t index = 0; index < count; index++) {
        const layer_swapchain* swapchain = swapchains[index];
        struct cfx_timing* timing = swapchain->timing;
        /* Only for a present that becomes a frame, and only while the driver keeps up. */
        bool ask = timing->calibrated && !timing->refused && timing->outstanding < QUERY_LIMIT
                   && swapchain->previous_start_ns != 0;
        uint64_t id = 0;

        if (own_ids != NULL) {
            /* The application numbers its presents: its number is the one the result will carry. */
            timing->application_ids = true;
            id = own_ids->pPresentIds != NULL && index < own_ids->swapchainCount ? own_ids->pPresentIds[index] : 0;
        } else if (!timing->application_ids && ask) {
            id = timing->last_id + 1;
        }

        present->timing[index] = (VkPresentTimingInfoEXT){
            .sType = VK_STRUCTURE_TYPE_PRESENT_TIMING_INFO_EXT,
            .timeDomainId = timing->domain_id,
        };

        if (ask && id != 0) {
            present->timing[index].presentStageQueries = timing->stages;
            present->id[index] = id;
            any = true;
        }
    }

    if (!any) {
        memset(present->id, 0, sizeof(present->id));
        return original;
    }

    present->timings = (VkPresentTimingsInfoEXT){
        .sType = VK_STRUCTURE_TYPE_PRESENT_TIMINGS_INFO_EXT,
        .pNext = original->pNext,
        .swapchainCount = count,
        .pTimingInfos = present->timing,
    };
    present->info = *original;
    present->info.pNext = &present->timings;

    if (own_ids == NULL) {
        present->ids = (VkPresentId2KHR){
            .sType = VK_STRUCTURE_TYPE_PRESENT_ID_2_KHR,
            .pNext = &present->timings,
            .swapchainCount = count,
            .pPresentIds = present->id,
        };
        present->info.pNext = &present->ids;

        for (uint32_t index = 0; index < count; index++) {
            if (present->id[index] != 0) {
                swapchains[index]->timing->last_id = present->id[index];
            }
        }
    }

    present->active = true;
    return &present->info;
}

bool cfx_timing_present_refused(const cfx_timing_present* present, VkResult result) {
    return present->active && result == VK_ERROR_PRESENT_TIMING_QUEUE_FULL_EXT;
}

void cfx_timing_refused(layer_swapchain* swapchain) {
    if (swapchain->timing != NULL && !swapchain->timing->refused) {
        swapchain->timing->refused = true;
        cfx_log("present timing: the driver refused a request on swap chain %u although %u of its %u result slots "
                "were free; the swap chain is not asked again",
                swapchain->info.swapchain_id, RESULT_SLOTS - swapchain->timing->outstanding, RESULT_SLOTS);
    }
}

void cfx_timing_frame(layer_swapchain* swapchain, const cfx_frame* frame, uint64_t id, uint64_t now) {
    struct cfx_timing* timing = swapchain->timing;

    /* Nothing to wait for and nobody waiting before it: it goes at once. */
    if (timing == NULL || (id == 0 && timing->count == 0)) {
        cfx_link_add_frame(frame, now);
        return;
    }

    if (timing->count == WAITING_FRAMES) {
        release_oldest(timing, now);
    }

    waiting_frame* added = &timing->waiting[(timing->head + timing->count) % WAITING_FRAMES];

    added->frame = *frame;
    added->id = id;
    added->since_ns = now;
    added->resolved = false;
    timing->count++;

    if (id != 0) {
        timing->outstanding++;
        timing->asked++;
    }
}

/* A stage time on CLOCK_MONOTONIC, or 0 when the driver has none or it cannot belong to the frame. */
static uint64_t stage_time(struct cfx_timing* timing, const cfx_frame* frame, VkPresentStageFlagsEXT stage,
                           uint64_t time) {
    if (time == 0) {
        return 0;
    }

    uint64_t monotonic = (uint64_t)((int64_t)time + timing->offset_ns[stage_index(stage)]);

    if (monotonic + TOLERANCE_NS < frame->present_start_ns || monotonic > frame->present_start_ns + HORIZON_NS) {
        timing->implausible++;
        return 0;
    }

    /* The two clocks are read one after the other: a result a hair before its present is its present. */
    return monotonic < frame->present_start_ns ? frame->present_start_ns : monotonic;
}

static void take_result(const layer_device* device, layer_swapchain* swapchain, const VkPastPresentationTimingEXT* result,
                        uint64_t now) {
    struct cfx_timing* timing = swapchain->timing;

    timing->answered++;

    if (timing->outstanding > 0) {
        timing->outstanding--;
    }

    /* The driver may answer in another time domain than it was asked in. */
    if (result->timeDomainId != timing->domain_id) {
        timing->domain = result->timeDomain;
        timing->domain_id = result->timeDomainId;
        timing->calibrated_ns = 0;
        calibrate(device, swapchain->handle, timing, now);
    }

    waiting_frame* waiting = NULL;

    for (uint32_t index = 0; index < timing->count && waiting == NULL; index++) {
        waiting_frame* candidate = &timing->waiting[(timing->head + index) % WAITING_FRAMES];

        if (candidate->id == result->presentId && !candidate->resolved) {
            waiting = candidate;
        }
    }

    /* Its frame went on without it, or was never built. */
    if (waiting == NULL || result->presentId == 0) {
        timing->unmatched++;
        return;
    }

    waiting->resolved = true;

    if (!timing->calibrated) {
        return;
    }

    for (uint32_t index = 0; index < result->presentStageCount; index++) {
        VkPresentStageFlagsEXT stage = result->pPresentStages[index].stage;
        uint64_t time = stage_time(timing, &waiting->frame, stage, result->pPresentStages[index].time);

        if (stage == timing->displayed_stage) {
            waiting->frame.displayed_ns = time;
        } else if (stage == VK_PRESENT_STAGE_QUEUE_OPERATIONS_END_BIT_EXT) {
            waiting->frame.render_complete_ns = time;
        }
    }

    if (waiting->frame.displayed_ns != 0) {
        timing->displayed++;
        timing->latency_sum_ns += waiting->frame.displayed_ns - waiting->frame.present_start_ns;
    }
}

void cfx_timing_poll(const layer_device* device, layer_swapchain* swapchain, bool streaming, uint64_t now) {
    struct cfx_timing* timing = swapchain->timing;

    if (timing == NULL) {
        return;
    }

    if (!streaming) {
        /* Nobody wants the frames any more. What the driver still answers finds no frame. */
        timing->head = 0;
        timing->count = 0;
    }

    /* A driver that stops answering is not asked on: every present it owes a result for holds one
     * of its slots, and a present it has no slot for it refuses - which the application would pay
     * for. The frames go on without display times until it answers again. */
    for (int round = 0; timing->outstanding > 0 && round < 4; round++) {
        VkPresentStageTimeEXT stages[RESULTS_PER_CALL][STAGE_COUNT];
        VkPastPresentationTimingEXT results[RESULTS_PER_CALL];

        for (uint32_t index = 0; index < RESULTS_PER_CALL; index++) {
            results[index] = (VkPastPresentationTimingEXT){
                .sType = VK_STRUCTURE_TYPE_PAST_PRESENTATION_TIMING_EXT,
                .presentStageCount = STAGE_COUNT,
                .pPresentStages = stages[index],
            };
        }

        VkPastPresentationTimingInfoEXT which = {
            .sType = VK_STRUCTURE_TYPE_PAST_PRESENTATION_TIMING_INFO_EXT,
            .swapchain = swapchain->handle,
        };
        VkPastPresentationTimingPropertiesEXT past = {
            .sType = VK_STRUCTURE_TYPE_PAST_PRESENTATION_TIMING_PROPERTIES_EXT,
            .presentationTimingCount = RESULTS_PER_CALL,
            .pPresentationTimings = results,
        };
        VkResult result = device->GetPastPresentationTimingEXT(device->handle, &which, &past);

        if (result != VK_SUCCESS && result != VK_INCOMPLETE) {
            break;
        }

        for (uint32_t index = 0; index < past.presentationTimingCount && index < RESULTS_PER_CALL; index++) {
            take_result(device, swapchain, &results[index], now);
        }

        if (result != VK_INCOMPLETE) {
            break;
        }
    }

    release_ready(timing, now);

    if (streaming && now - timing->calibrated_ns >= CALIBRATION_INTERVAL_NS) {
        calibrate(device, swapchain->handle, timing, now);
    }

    if (now - timing->logged_ns >= LOG_INTERVAL_NS && cfx_log_enabled()) {
        VkSwapchainTimingPropertiesEXT refresh = {.sType = VK_STRUCTURE_TYPE_SWAPCHAIN_TIMING_PROPERTIES_EXT};
        uint64_t counter = 0;
        VkResult known = device->GetSwapchainTimingPropertiesEXT != NULL
                             ? device->GetSwapchainTimingPropertiesEXT(device->handle, swapchain->handle, &refresh, &counter)
                             : VK_NOT_READY;

        timing->logged_ns = now;
        cfx_log("present timing: swap chain %u: asked %llu, answered %llu, with a display time %llu, implausible %llu, "
                "unmatched %llu, waiting %u, mean present-to-display %.3f ms, refresh %s %.3f ms",
                swapchain->info.swapchain_id, (unsigned long long)timing->asked, (unsigned long long)timing->answered,
                (unsigned long long)timing->displayed, (unsigned long long)timing->implausible,
                (unsigned long long)timing->unmatched, timing->count,
                timing->displayed > 0 ? (double)timing->latency_sum_ns / (double)timing->displayed / 1e6 : 0.0,
                known == VK_SUCCESS ? "duration" : "not known,", (double)refresh.refreshDuration / 1e6);
    }
}

#endif /* CFX_HAVE_PRESENT_TIMING */
