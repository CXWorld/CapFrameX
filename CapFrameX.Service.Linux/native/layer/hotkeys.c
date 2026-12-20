#include "hotkeys.h"

#include <string.h>

/* linux/input-event-codes.h, for the modifiers of a keyboard without a keymap. */
enum {
    KEY_LEFTCTRL = 29,
    KEY_LEFTSHIFT = 42,
    KEY_RIGHTSHIFT = 54,
    KEY_LEFTALT = 56,
    KEY_RIGHTCTRL = 97,
    KEY_RIGHTALT = 100,
    KEY_LEFTMETA = 125,
    KEY_RIGHTMETA = 126,
};

static uint32_t modifier_of_keysym(uint32_t keysym) {
    switch (keysym) {
        case 0xffe1: /* Shift_L */
        case 0xffe2: /* Shift_R */
            return CFX_MODIFIER_SHIFT;

        case 0xffe3: /* Control_L */
        case 0xffe4: /* Control_R */
            return CFX_MODIFIER_CTRL;

        case 0xffe7: /* Meta_L */
        case 0xffe8: /* Meta_R */
        case 0xffe9: /* Alt_L */
        case 0xffea: /* Alt_R */
            return CFX_MODIFIER_ALT;

        case 0xffeb: /* Super_L */
        case 0xffec: /* Super_R */
            return CFX_MODIFIER_SUPER;

        default: /* AltGr (ISO_Level3_Shift) is a key of its own, no Alt */
            return 0;
    }
}

static uint32_t modifier_of_position(uint32_t key) {
    switch (key) {
        case KEY_LEFTSHIFT:
        case KEY_RIGHTSHIFT:
            return CFX_MODIFIER_SHIFT;

        case KEY_LEFTCTRL:
        case KEY_RIGHTCTRL:
            return CFX_MODIFIER_CTRL;

        case KEY_LEFTALT:
        case KEY_RIGHTALT:
            return CFX_MODIFIER_ALT;

        case KEY_LEFTMETA:
        case KEY_RIGHTMETA:
            return CFX_MODIFIER_SUPER;

        default:
            return 0;
    }
}

/*
 * The keys of one hotkey on one layout. The symbol without shift decides: "Alt+Z" is the key that
 * says Z. A symbol only shift gives comes second - the digits of a French keyboard, and the keypad's,
 * which the keymap has on the level of Num Lock. A layout without the symbol leaves the position.
 */
static void resolve(cfx_keyboard* keyboard, uint32_t group, uint32_t index) {
    const cfx_hotkey* hotkey = &keyboard->wanted.hotkeys[index];
    const uint8_t bit = (uint8_t)(1u << index);

    for (uint32_t level = 0; keyboard->mapped && hotkey->keysym != 0 && level < CFX_KEY_LEVELS; level++) {
        bool found = false;

        for (uint32_t key = 0; key < CFX_KEY_COUNT; key++) {
            if (keyboard->keysyms[group][key][level] == hotkey->keysym) {
                keyboard->trigger[group][key] |= bit;
                found = true;
            }
        }

        if (found) {
            return;
        }
    }

    if (hotkey->key_code > 0 && hotkey->key_code < CFX_KEY_COUNT) {
        keyboard->trigger[group][hotkey->key_code] |= bit;
    }
}

static void work_out(cfx_keyboard* keyboard) {
    memset(keyboard->trigger, 0, sizeof(keyboard->trigger));

    for (uint32_t group = 0; group < CFX_KEY_GROUPS; group++) {
        for (uint32_t index = 0; index < keyboard->wanted.count; index++) {
            resolve(keyboard, group, index);
        }
    }

    for (uint32_t key = 0; key < CFX_KEY_COUNT; key++) {
        keyboard->modifier[key] = (uint8_t)(keyboard->mapped ? modifier_of_keysym(keyboard->keysyms[0][key][0])
                                                             : modifier_of_position(key));
    }
}

void cfx_keyboard_set_hotkeys(cfx_keyboard* keyboard, const cfx_hotkeys* wanted) {
    keyboard->wanted = *wanted;

    if (keyboard->wanted.count > CFX_MAX_HOTKEYS) {
        keyboard->wanted.count = CFX_MAX_HOTKEYS;
    }

    work_out(keyboard);
}

void cfx_keyboard_begin_map(cfx_keyboard* keyboard) {
    memset(keyboard->keysyms, 0, sizeof(keyboard->keysyms));
    keyboard->mapped = false;
}

void cfx_keyboard_set_keysym(cfx_keyboard* keyboard, uint32_t key, uint32_t group, uint32_t level, uint32_t keysym) {
    if (key < CFX_KEY_COUNT && group < CFX_KEY_GROUPS && level < CFX_KEY_LEVELS) {
        keyboard->keysyms[group][key][level] = keysym;
    }
}

void cfx_keyboard_end_map(cfx_keyboard* keyboard, uint32_t groups) {
    keyboard->mapped = groups > 0;
    keyboard->groups = groups < CFX_KEY_GROUPS ? groups : CFX_KEY_GROUPS;
    work_out(keyboard);
}

void cfx_keyboard_set_group(cfx_keyboard* keyboard, uint32_t group) {
    keyboard->group = group < CFX_KEY_GROUPS ? group : 0;
}

void cfx_keyboard_release_all(cfx_keyboard* keyboard) {
    memset(keyboard->down, 0, sizeof(keyboard->down));
}

void cfx_keyboard_hold(cfx_keyboard* keyboard, uint32_t key) {
    if (key < CFX_KEY_COUNT) {
        keyboard->down[key] = 1;
    }
}

bool cfx_keyboard_key(cfx_keyboard* keyboard, uint32_t key, bool down) {
    if (key >= CFX_KEY_COUNT) {
        return false;
    }

    bool pressed = down && !keyboard->down[key];

    keyboard->down[key] = down ? 1 : 0;
    return pressed;
}

uint32_t cfx_keyboard_modifiers(const cfx_keyboard* keyboard) {
    uint32_t modifiers = 0;

    for (uint32_t key = 0; key < CFX_KEY_COUNT; key++) {
        if (keyboard->down[key]) {
            modifiers |= keyboard->modifier[key];
        }
    }

    return modifiers;
}

const cfx_hotkey* cfx_keyboard_match(const cfx_keyboard* keyboard, uint32_t key, uint32_t modifiers) {
    if (key >= CFX_KEY_COUNT) {
        return NULL;
    }

    uint32_t hotkeys = keyboard->trigger[keyboard->group][key];

    for (uint32_t index = 0; hotkeys != 0; index++, hotkeys >>= 1) {
        if ((hotkeys & 1u) != 0 && keyboard->wanted.hotkeys[index].modifiers == modifiers) {
            return &keyboard->wanted.hotkeys[index];
        }
    }

    return NULL;
}

bool cfx_keyboard_needs_group(const cfx_keyboard* keyboard, uint32_t key) {
    for (uint32_t group = 1; key < CFX_KEY_COUNT && group < keyboard->groups; group++) {
        if (keyboard->trigger[group][key] != keyboard->trigger[0][key]) {
            return true;
        }
    }

    return false;
}
