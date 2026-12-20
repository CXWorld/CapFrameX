/* Which key press completes which combination, on which keyboard layout (layer/hotkeys.c). */
#include "check.h"
#include "hotkeys.h"

#include <string.h>

enum { F11 = 87, R = 19, Y = 21, Z = 44, ONE = 2, KP7 = 71, LEFTALT = 56, RIGHTALT = 100, LEFTCTRL = 29,
       RIGHTCTRL = 97, LEFTSHIFT = 42, CAPS = 58, W = 17 };

static cfx_keyboard keyboard;

static cfx_hotkeys wanted(uint32_t count, const cfx_hotkey* hotkeys) {
    cfx_hotkeys list = {.count = count};
    memcpy(list.hotkeys, hotkeys, count * sizeof(*hotkeys));
    return list;
}

static const cfx_hotkey f11 = {1, 0, 0xffc8, F11};
static const cfx_hotkey alt_r = {2, CFX_MODIFIER_ALT, 'r', R};
static const cfx_hotkey alt_z = {3, CFX_MODIFIER_ALT, 'z', Z};
static const cfx_hotkey one = {4, 0, '1', ONE};
static const cfx_hotkey keypad7 = {5, 0, 0xffb7, KP7};

static void reset(uint32_t count, const cfx_hotkey* hotkeys) {
    cfx_hotkeys list = wanted(count, hotkeys);
    memset(&keyboard, 0, sizeof(keyboard));
    cfx_keyboard_set_hotkeys(&keyboard, &list);
}

/* The id of the hotkey a press completes, 0 for none. */
static uint32_t press(uint32_t key) {
    uint32_t modifiers = cfx_keyboard_modifiers(&keyboard);

    if (!cfx_keyboard_key(&keyboard, key, true)) {
        return 0;
    }

    const cfx_hotkey* hotkey = cfx_keyboard_match(&keyboard, key, modifiers);
    return hotkey != NULL ? hotkey->id : 0;
}

static void release(uint32_t key) {
    CHECK(!cfx_keyboard_key(&keyboard, key, false));
}

static void set(uint32_t group, uint32_t key, uint32_t plain, uint32_t shifted) {
    cfx_keyboard_set_keysym(&keyboard, key, group, 0, plain);
    cfx_keyboard_set_keysym(&keyboard, key, group, 1, shifted);
}

static void set_modifiers(uint32_t group) {
    set(group, LEFTALT, 0xffe9, 0xffe7);
    set(group, RIGHTALT, 0xfe03, 0);
    set(group, LEFTCTRL, 0xffe3, 0);
    set(group, RIGHTCTRL, 0xffe4, 0);
    set(group, LEFTSHIFT, 0xffe1, 0);
    set(group, F11, 0xffc8, 0xffc8);
}

/* Without a keymap: positions, and either Alt. */
static void test_positions(void) {
    const cfx_hotkey hotkeys[] = {f11, alt_r};
    reset(2, hotkeys);

    CHECK(press(F11) == 1);
    CHECK(press(F11) == 0); /* a repeat */
    release(F11);
    CHECK(press(F11) == 1);
    release(F11);

    CHECK(press(R) == 0);
    release(R);
    CHECK(press(LEFTALT) == 0);
    CHECK(press(F11) == 0); /* not this combination: exactly the modifiers named */
    release(F11);
    CHECK(press(R) == 2);
    release(R);
    CHECK(press(LEFTSHIFT) == 0);
    CHECK(press(R) == 0);
    release(R);
    release(LEFTSHIFT);
    release(LEFTALT);
    CHECK(press(RIGHTALT) == 0);
    CHECK(press(R) == 2);
    release(R);
    release(RIGHTALT);

    /* Other keys of a game do not matter, only modifiers do. */
    CHECK(press(W) == 0);
    CHECK(press(F11) == 1);
}

static void test_focus(void) {
    const cfx_hotkey hotkeys[] = {f11, alt_r};
    reset(2, hotkeys);

    /* The focus came while F11 and Alt were held: F11 is no press, Alt counts. */
    cfx_keyboard_hold(&keyboard, F11);
    cfx_keyboard_hold(&keyboard, LEFTALT);
    CHECK(press(F11) == 0);
    CHECK(press(R) == 2);

    /* The focus went with both held; whatever was released elsewhere is not held any more. */
    cfx_keyboard_release_all(&keyboard);
    CHECK(cfx_keyboard_modifiers(&keyboard) == 0);
    CHECK(press(F11) == 1);
}

/* Two layouts, American and German: Z and Y change places. */
static void test_layouts(void) {
    const cfx_hotkey hotkeys[] = {f11, alt_z};
    reset(2, hotkeys);
    cfx_keyboard_begin_map(&keyboard);
    set_modifiers(0);
    set_modifiers(1);
    set(0, Z, 'z', 'Z');
    set(0, Y, 'y', 'Y');
    set(1, Y, 'z', 'Z');
    set(1, Z, 'y', 'Y');
    cfx_keyboard_end_map(&keyboard, 2);

    CHECK(!cfx_keyboard_needs_group(&keyboard, F11));
    CHECK(cfx_keyboard_needs_group(&keyboard, Z));
    CHECK(cfx_keyboard_needs_group(&keyboard, Y));

    press(LEFTALT);
    CHECK(press(Y) == 0);
    CHECK(press(Z) == 3);
    release(Y);
    release(Z);
    cfx_keyboard_set_group(&keyboard, 1);
    CHECK(press(Z) == 0);
    CHECK(press(Y) == 3);
    release(Y);
    release(LEFTALT);

    /* AltGr is no Alt where the layout says so. */
    press(RIGHTALT);
    CHECK(press(Y) == 0);
    release(RIGHTALT);
    CHECK(press(F11) == 1);
}

/* A French keyboard has its digits with shift, a Russian one no Latin letter at all; and somebody
 * made Caps Lock a Ctrl key. */
static void test_symbols_that_are_elsewhere(void) {
    const cfx_hotkey ctrl_r = {6, CFX_MODIFIER_CTRL, 'r', R};
    const cfx_hotkey hotkeys[] = {one, ctrl_r, keypad7};
    reset(3, hotkeys);
    cfx_keyboard_begin_map(&keyboard);
    set_modifiers(0);
    set(0, CAPS, 0xffe3, 0);
    set(0, ONE, '&', '1');
    set(0, R, 0x6cb, 0x6eb); /* Cyrillic */
    set(0, KP7, 0xff95, 0xffb7);
    cfx_keyboard_end_map(&keyboard, 1);

    CHECK(press(ONE) == 4);
    CHECK(press(KP7) == 5);
    press(CAPS);
    CHECK(press(R) == 6);
}

static void test_limits(void) {
    cfx_hotkeys many = {.count = 4000};
    const cfx_hotkey odd = {9, 0, 0, 100000};

    for (uint32_t index = 0; index < CFX_MAX_HOTKEYS; index++) {
        many.hotkeys[index] = odd;
    }

    memset(&keyboard, 0, sizeof(keyboard));
    cfx_keyboard_set_hotkeys(&keyboard, &many);
    CHECK(keyboard.wanted.count == CFX_MAX_HOTKEYS);
    CHECK(!cfx_keyboard_key(&keyboard, CFX_KEY_COUNT, true));
    CHECK(cfx_keyboard_match(&keyboard, 100000, 0) == NULL);
    cfx_keyboard_hold(&keyboard, 100000);
    cfx_keyboard_set_group(&keyboard, 77);
    cfx_keyboard_set_keysym(&keyboard, 100000, 9, 9, 1);
    CHECK(press(F11) == 0);
}

int main(void) {
    test_positions();
    test_focus();
    test_layouts();
    test_symbols_that_are_elsewhere();
    test_limits();
    return failures == 0 ? 0 : 1;
}
