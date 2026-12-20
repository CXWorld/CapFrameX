/* What the layer keeps of the application's Vulkan objects; shared by layer.c and present_timing.c. */
#ifndef CAPFRAMEX_LAYER_H
#define CAPFRAMEX_LAYER_H

#include <stdbool.h>
#include <stdint.h>

#include <vulkan/vk_layer.h>
#include <vulkan/vulkan.h>

#include "link.h"

/* Display times need Vulkan headers that know VK_EXT_present_timing (1.4.335 or later). Built
 * against older ones the layer measures what it always did, and the switch does nothing. */
#ifdef VK_EXT_present_timing
#define CFX_HAVE_PRESENT_TIMING 1
#endif

struct cfx_timing;

typedef struct layer_instance {
    struct layer_instance* next;
    void* key;
    VkInstance handle;
    PFN_vkGetInstanceProcAddr GetInstanceProcAddr;
    PFN_vkDestroyInstance DestroyInstance;
    PFN_vkGetPhysicalDeviceProperties GetPhysicalDeviceProperties;
    PFN_vkEnumerateDeviceExtensionProperties EnumerateDeviceExtensionProperties;
    /* Only on an instance that has VK_KHR_get_surface_capabilities2; NULL otherwise. */
    PFN_vkGetPhysicalDeviceSurfaceCapabilities2KHR GetPhysicalDeviceSurfaceCapabilities2KHR;
    /* Of the window systems the application enabled; NULL for the others. Their own types need the
     * headers of each window system, and all this does with them is to pass them on. */
    PFN_vkVoidFunction CreateXlibSurfaceKHR;
    PFN_vkVoidFunction CreateXcbSurfaceKHR;
    PFN_vkVoidFunction CreateWaylandSurfaceKHR;
    PFN_vkDestroySurfaceKHR DestroySurfaceKHR;
} layer_instance;

typedef struct layer_device {
    struct layer_device* next;
    void* key;
    VkDevice handle;
    VkPhysicalDevice physical_device;
    PFN_vkGetDeviceProcAddr GetDeviceProcAddr;
    PFN_vkDestroyDevice DestroyDevice;
    PFN_vkCreateSwapchainKHR CreateSwapchainKHR;
    PFN_vkDestroySwapchainKHR DestroySwapchainKHR;
    PFN_vkQueuePresentKHR QueuePresentKHR;
    uint32_t vendor_id;
    uint32_t device_id;
    uint32_t driver_version;
    char gpu_name[VK_MAX_PHYSICAL_DEVICE_NAME_SIZE];

    /* Display times: set when the layer itself enabled VK_EXT_present_timing on this device. */
    bool timing;
    PFN_vkGetPhysicalDeviceSurfaceCapabilities2KHR GetPhysicalDeviceSurfaceCapabilities2KHR;
#ifdef CFX_HAVE_PRESENT_TIMING
    PFN_vkSetSwapchainPresentTimingQueueSizeEXT SetSwapchainPresentTimingQueueSizeEXT;
    PFN_vkGetSwapchainTimeDomainPropertiesEXT GetSwapchainTimeDomainPropertiesEXT;
    PFN_vkGetSwapchainTimingPropertiesEXT GetSwapchainTimingPropertiesEXT;
    PFN_vkGetPastPresentationTimingEXT GetPastPresentationTimingEXT;
    PFN_vkGetCalibratedTimestampsKHR GetCalibratedTimestampsKHR;
#endif
} layer_device;

typedef struct layer_swapchain {
    struct layer_swapchain* next;
    VkDevice device;
    VkSwapchainKHR handle;
    cfx_layer_swapchain info;
    uint64_t frame_number;
    uint64_t previous_start_ns; /* 0 until it presented once */
    uint64_t previous_end_ns;
    struct cfx_timing* timing;  /* NULL unless the layer asks the driver for its display times */
    uint64_t mode_told_ns;      /* when the daemon was last told of a changed present mode */
    bool mode_untold;           /* the mode changed since, and the daemon does not know yet */
} layer_swapchain;

#endif /* CAPFRAMEX_LAYER_H */
