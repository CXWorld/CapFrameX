/*
 * Display times through VK_EXT_present_timing - an experiment behind a switch.
 *
 * With CAPFRAMEX_LAYER_PRESENT_TIMING=1 in a program's environment the layer does what it does
 * nowhere else: it changes what the application asked for. It enables the extension (and the
 * two it builds on) for the application's instance and device, creates the swap chain with the
 * flags the extension needs, and adds a request for feedback and a present id to every present.
 * The driver then says, a few frames later, when each image left for the display, and the frame
 * is held back until that is known. Without the switch none of this code runs.
 *
 * An application that uses the extension itself is left alone where it does: a swap chain it
 * created for its own timing, and with it the requests and results of that swap chain, are its
 * own. A device on which it merely enabled the extension is used as it is.
 *
 * Every function is called from layer.c; those that touch a swap chain with the layer's state
 * lock held.
 */
#ifndef CAPFRAMEX_LAYER_PRESENT_TIMING_H
#define CAPFRAMEX_LAYER_PRESENT_TIMING_H

#include "layer.h"

#define CFX_TIMING_MAX_SWAPCHAINS 4

/* Whether the switch is on, in a build that knows the extension. */
bool cfx_timing_requested(void);

/* The instance extensions the layer has to add to the application's, at most two. */
uint32_t cfx_timing_instance_extensions(const VkInstanceCreateInfo* info, const char* add[2]);

/* What a device is created from instead of the application's own create info. */
typedef struct {
    VkDeviceCreateInfo info;
    const char** extensions; /* allocated; the caller frees it after the device was created */
#ifdef CFX_HAVE_PRESENT_TIMING
    VkPhysicalDevicePresentTimingFeaturesEXT timing_features;
    VkPhysicalDevicePresentId2FeaturesKHR id_features;
#endif
} cfx_timing_device_request;

typedef enum {
    CFX_TIMING_DEVICE_WITHOUT,  /* no display times on this device */
    CFX_TIMING_DEVICE_EXTENDED, /* create it from `request`, which adds what the layer needs */
    CFX_TIMING_DEVICE_AS_IT_IS, /* the application enables all of it itself */
} cfx_timing_device_plan;

/* How a device gets display times, if at all. */
cfx_timing_device_plan cfx_timing_device_request_for(const layer_instance* instance, VkPhysicalDevice physical_device,
                                                     const VkDeviceCreateInfo* original,
                                                     cfx_timing_device_request* request);

/* After a device was created with the extension on, either way: takes its functions from it. */
void cfx_timing_device_created(layer_device* device, const layer_instance* instance, PFN_vkGetDeviceProcAddr gdpa);

/* True when the surface delivers display times; `modified` is then what the swap chain is created from. */
bool cfx_timing_swapchain_request_for(const layer_device* device, const VkSwapchainCreateInfoKHR* original,
                                      VkSwapchainCreateInfoKHR* modified, uint32_t* stages);

/* After a swap chain was created from such a request. Leaves swapchain->timing NULL when the
 * driver does not go along after all. */
void cfx_timing_swapchain_created(const layer_device* device, layer_swapchain* swapchain, uint32_t stages, uint64_t now_ns);

/* Sends what still waits, without a display time, and frees the swap chain's timing state. */
void cfx_timing_swapchain_destroyed(layer_swapchain* swapchain, uint64_t now_ns);

/* One present on its way down, with the layer's requests added. */
typedef struct {
    bool active; /* `info` differs from the application's */
    uint64_t id[CFX_TIMING_MAX_SWAPCHAINS]; /* per swap chain: the id its result will carry; 0: not asked */
    VkPresentInfoKHR info;
#ifdef CFX_HAVE_PRESENT_TIMING
    VkPresentTimingsInfoEXT timings;
    VkPresentTimingInfoEXT timing[CFX_TIMING_MAX_SWAPCHAINS];
    VkPresentId2KHR ids;
#endif
} cfx_timing_present;

/* Decides for which swap chains of a present the driver is asked. Returns what to pass down:
 * the application's present info, or present->info. `swapchains` holds one entry per swap chain
 * of the present, NULL for one the layer does not know. */
const VkPresentInfoKHR* cfx_timing_present_begin(const layer_device* device, layer_swapchain* const* swapchains,
                                                 const VkPresentInfoKHR* original, cfx_timing_present* present);

/* True for the one error a present can fail with because of the layer's request: the driver had
 * no slot for its result. The layer never asks without a free slot, so this is not expected; if
 * it happens, the present is repeated as the application made it - whether a driver allows that
 * after this error is not known - and the swap chain is not asked again. */
bool cfx_timing_present_refused(const cfx_timing_present* present, VkResult result);

/* After such a refusal: no more requests on this swap chain. */
void cfx_timing_refused(layer_swapchain* swapchain);

/* A frame of a swap chain with timing state: it is sent once its display time is known, in order.
 * `id` is what cfx_timing_present_begin chose for it. */
void cfx_timing_frame(layer_swapchain* swapchain, const cfx_frame* frame, uint64_t id, uint64_t now_ns);

/* Takes the results the driver has, and sends the frames that are complete. With `streaming`
 * false, what waits is thrown away. */
void cfx_timing_poll(const layer_device* device, layer_swapchain* swapchain, bool streaming, uint64_t now_ns);

#endif /* CAPFRAMEX_LAYER_PRESENT_TIMING_H */
