/*
 * Reads the keys of a program whose window is an X11 window, under XWayland too.
 *
 * Over a connection of the layer's own, so nothing the game does with its one is touched. An X
 * server reports keys to whoever asks, whichever window has the focus, so the layer asks for them
 * (XInput 2 raw events) only while a window of this program has it, and stops when it goes. They are
 * events, not a key state that is polled: a press between two frames is not missed.
 *
 * Nothing here waits for the server but the connect itself. Every question is sent in one step and
 * its answer taken in a later one.
 */
#ifndef CAPFRAMEX_LAYER_KEYS_X11_H
#define CAPFRAMEX_LAYER_KEYS_X11_H

#include <stdbool.h>
#include <stdint.h>

#include "hotkeys.h"

typedef enum {
    CFX_KEYS_STARTING, /* not known yet who has the focus */
    CFX_KEYS_READING,
    CFX_KEYS_FAILED,   /* stays so until it is stopped */
} cfx_keys_status;

/* Connects to a display, the one of $DISPLAY for NULL. False when that cannot be done. */
bool cfx_x11_start(const char* display);

/* Ends it. A forked child must not say goodbye on its parent's connection: own is false there. */
void cfx_x11_stop(bool own);

/* The windows of a process, whichever they are: for a program whose X11 surface another layer above
 * this one replaced (gamescope's). They are the children of the root whose _NET_WM_PID is pid; the
 * reader fails when it finds none. */
void cfx_x11_find_windows_of(int32_t pid);

/* A window the program presents to, and one it has no more. */
void cfx_x11_add_window(uint32_t window);
void cfx_x11_remove_window(uint32_t window);

/*
 * Takes what the server sent and asks the next question. Calls pressed for every hotkey that was
 * pressed. Returns whether an answer is awaited, so that the next step is worth taking soon.
 */
bool cfx_x11_step(cfx_keyboard* keyboard, void (*pressed)(const cfx_hotkey* hotkey));

cfx_keys_status cfx_x11_status(void);

#endif /* CAPFRAMEX_LAYER_KEYS_X11_H */
