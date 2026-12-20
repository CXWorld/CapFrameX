/*
 * Reads the keys of a program whose window is a Wayland surface.
 *
 * A compositor sends keys only to the client whose surface has the focus, so this has to be the
 * game's own connection. It gets a queue of its own there: the keyboard the layer creates is one
 * more object of the client, its events are never handed to the game's code, and the game's
 * keyboard gets the same keys as before.
 *
 * Nothing here reads the connection. The game and the driver do, in every frame, and what they read
 * for the layer's queue waits there. To read as well would mean to wait for every other thread that
 * is about to read.
 */
#ifndef CAPFRAMEX_LAYER_KEYS_WAYLAND_H
#define CAPFRAMEX_LAYER_KEYS_WAYLAND_H

#include <stdbool.h>

#include "hotkeys.h"
#include "keys_x11.h" /* cfx_keys_status */

/* display is the program's struct wl_display. False when its keys cannot be read. */
bool cfx_wayland_start(void* display);

/*
 * Whether a display is the connection gamescope's Vulkan layer made to gamescope for the X11
 * window of a game: the one of $GAMESCOPE_WAYLAND_DISPLAY. A Wayland program inside gamescope is
 * connected to it too; that one has no X11 window.
 */
bool cfx_wayland_is_gamescope(void* display);

/* Ends it. Without the display - the program may have closed it - everything is only forgotten. */
void cfx_wayland_stop(bool display_lives);

/* Takes the events that were read for the layer, and calls pressed for every hotkey pressed. */
void cfx_wayland_step(cfx_keyboard* keyboard, void (*pressed)(const cfx_hotkey* hotkey));

cfx_keys_status cfx_wayland_status(void);

#endif /* CAPFRAMEX_LAYER_KEYS_WAYLAND_H */
