/*
 * The hotkeys of the CapFrameX service, read inside the game: on a Linux desktop the one way that
 * does not depend on what the desktop offers, because a program's own window gets its keys.
 *
 * Until the daemon hands over hotkeys - which it does for a process somebody subscribed to - this
 * only remembers which surfaces the program made: no connection, no object, no question to anybody.
 * The keys go to the game as before; nothing is grabbed or held back.
 *
 * Called with the layer's state lock held (layer.c), as the link is.
 */
#ifndef CAPFRAMEX_LAYER_KEYS_H
#define CAPFRAMEX_LAYER_KEYS_H

#include <stdbool.h>
#include <stdint.h>

#include <vulkan/vulkan.h>

#include "capframex_protocol.h"

/* Surfaces as the program makes them. handle is its Display or struct wl_display. */
void cfx_keys_x11_surface(VkInstance instance, VkSurfaceKHR surface, void* xlib_display, uint32_t window);
void cfx_keys_wayland_surface(VkInstance instance, VkSurfaceKHR surface, void* display);

/* Before a surface goes away: its window and its connection still exist, and may not afterwards. */
void cfx_keys_surface_destroyed(VkSurfaceKHR surface);

/* Before an instance goes away, with the surfaces a program left to it. */
void cfx_keys_instance_destroyed(VkInstance instance);

/* The program presents to this surface. */
void cfx_keys_surface_used(VkSurfaceKHR surface);

/* What the daemon wants to be told of; count 0 when nothing. */
void cfx_keys_set_hotkeys(const cfx_hotkeys* hotkeys);

/* In a child of the process that had the reader: it is the parent's, and only forgotten here. */
void cfx_keys_forked(void);

/* Whether there is anything to do, for the present that asks before it calls the next one. */
bool cfx_keys_wanted(void);

/* Does whatever is due, after a present. */
void cfx_keys_tick(uint64_t now_ns);

/* The layer's library is being unloaded, or the process ends. */
void cfx_keys_close(void);

#endif /* CAPFRAMEX_LAYER_KEYS_H */
