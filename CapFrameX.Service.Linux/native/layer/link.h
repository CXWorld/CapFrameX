/*
 * The layer's connection to the CapFrameX daemon.
 *
 * Nothing here has a thread or a lock of its own: every function is called from a Vulkan call of
 * the game with the layer's state lock held (layer.c), and none of them waits for anything. The
 * daemon may be missing, stopped or slow at any time; the game must not notice.
 */
#ifndef CAPFRAMEX_LAYER_LINK_H
#define CAPFRAMEX_LAYER_LINK_H

#include <stdbool.h>
#include <stdint.h>

#include "capframex_protocol.h"

#define CFX_LAYER_VERSION 3u /* 3: hotkeys */

/* What the application said about itself when it created its instance; goes into the hello. */
void cfx_link_set_application(const char* application_name, uint32_t application_version,
                              const char* engine_name, uint32_t engine_version, uint32_t api_version);

/* Whether the daemon asked for this process' frames. While it did not, no frame is built. */
bool cfx_link_streaming(void);

/* Buffers one frame; it leaves with the next cfx_link_tick that finds the buffer due, or at once
 * when the buffer is full. */
void cfx_link_add_frame(const cfx_frame* frame, uint64_t now_ns);

/* Tells the daemon about a swap chain that was created or destroyed, if it is connected. */
void cfx_link_send_swapchain(const cfx_layer_swapchain* swapchain);

/* A hotkey was pressed, and whether the keys can be read (keys.c). */
void cfx_link_send_hotkey_press(const cfx_hotkey_press* press);
void cfx_link_send_hotkey_state(const cfx_hotkey_state* state);

/* Sends the buffered frames now; before a swap chain goes away. */
void cfx_link_flush(uint64_t now_ns);

/*
 * Does whatever is due: tries to connect (once per second while there is no daemon), reads what
 * the daemon said (every 50 ms) and sends the buffered frames (10 ms after the oldest one).
 * Called after every present and when a swap chain is created.
 */
void cfx_link_tick(uint64_t now_ns);

/* Closes the connection for good: the layer's library is being unloaded. */
void cfx_link_close(void);

/* Implemented by layer.c: calls cfx_link_send_swapchain for every live swap chain. The link asks
 * for it after each connect, because a daemon that just started knows none of them. */
void cfx_layer_resend_swapchains(void);

/* Diagnostics for whoever debugs a game, and only when asked for: CAPFRAMEX_LAYER_DEBUG=1 writes
 * them to stderr, CAPFRAMEX_LAYER_DEBUG=/a/file appends them to that file. */
void cfx_log(const char* format, ...) __attribute__((format(printf, 1, 2)));

/* Whether those diagnostics are on, for what costs something to find out. */
bool cfx_log_enabled(void);

#endif /* CAPFRAMEX_LAYER_LINK_H */
