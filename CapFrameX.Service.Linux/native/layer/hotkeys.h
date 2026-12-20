/*
 * A keyboard as the layer sees it, and which of the wanted combinations a key press completes.
 *
 * No window system in here: keys_x11.c and keys_wayland.c say which key went down or up and what the
 * layout makes of the keys. Keys are Linux input codes (linux/input-event-codes.h); the X11 keycode
 * and the one of an XKB keymap is the same number plus 8.
 */
#ifndef CAPFRAMEX_LAYER_HOTKEYS_H
#define CAPFRAMEX_LAYER_HOTKEYS_H

#include <stdbool.h>
#include <stdint.h>

#include "capframex_protocol.h"

#define CFX_KEY_COUNT 248u /* codes 0..247; X11 has no keycode above 255 */
#define CFX_KEY_GROUPS 4u  /* layouts a keymap can hold */
#define CFX_KEY_LEVELS 2u  /* without and with shift */
#define CFX_XKB_OFFSET 8u

typedef struct {
    cfx_hotkeys wanted;

    /* What the keymap says. Without one (mapped is false) keys count by their position. */
    uint32_t keysyms[CFX_KEY_GROUPS][CFX_KEY_COUNT][CFX_KEY_LEVELS];
    uint32_t groups;
    uint32_t group; /* the active layout */
    bool mapped;

    /* Worked out from the two: one bit per hotkey whose key this is, and which modifier it is. */
    uint8_t trigger[CFX_KEY_GROUPS][CFX_KEY_COUNT];
    uint8_t modifier[CFX_KEY_COUNT];

    uint8_t down[CFX_KEY_COUNT]; /* 1 while the key is held */
} cfx_keyboard;

void cfx_keyboard_set_hotkeys(cfx_keyboard* keyboard, const cfx_hotkeys* wanted);

/* A new keymap: begin, the keysyms of every key, end. A keymap without groups is no keymap. */
void cfx_keyboard_begin_map(cfx_keyboard* keyboard);
void cfx_keyboard_set_keysym(cfx_keyboard* keyboard, uint32_t key, uint32_t group, uint32_t level, uint32_t keysym);
void cfx_keyboard_end_map(cfx_keyboard* keyboard, uint32_t groups);

void cfx_keyboard_set_group(cfx_keyboard* keyboard, uint32_t group);

/* The window lost the focus: what happens to the keys now nobody says. */
void cfx_keyboard_release_all(cfx_keyboard* keyboard);

/* A key that was held before anybody looked. It is no press, and it counts as a modifier. */
void cfx_keyboard_hold(cfx_keyboard* keyboard, uint32_t key);

/* A key went down or up. Returns whether it went down now; a repeat is no press. */
bool cfx_keyboard_key(cfx_keyboard* keyboard, uint32_t key, bool down);

/* The modifiers held now, CFX_MODIFIER_*. */
uint32_t cfx_keyboard_modifiers(const cfx_keyboard* keyboard);

/* Which hotkey this key completes with these modifiers; NULL when it is none of them. */
const cfx_hotkey* cfx_keyboard_match(const cfx_keyboard* keyboard, uint32_t key, uint32_t modifiers);

/* Whether the answer of cfx_keyboard_match depends on the active layout. */
bool cfx_keyboard_needs_group(const cfx_keyboard* keyboard, uint32_t key);

#endif /* CAPFRAMEX_LAYER_HOTKEYS_H */
