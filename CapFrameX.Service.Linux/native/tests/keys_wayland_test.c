/*
 * The Wayland key reader (layer/keys_wayland.c) against a connection that is played here: which
 * objects it makes on which queue, what it does with a keyboard's events, and that it leaves
 * nothing behind. The functions of libwayland-client and libxkbcommon are replaced.
 */
#include "../layer/keys_wayland.c"

#include <stdarg.h>
#include <stdlib.h>

#include "check.h"

struct wl_proxy {
    const char* kind;
    void (**listener)(void);
    bool on_queue;
    bool destroyed;
    int requests;
};

struct wl_event_queue {
    int alive;
};

static struct wl_proxy objects[16];
static int object_count, wrappers, flushes, dispatch_result;
static struct wl_event_queue queue;
static struct wl_proxy wrapper;
static void (*events)(void); /* what arrives with the next dispatch */
static char interfaces[3];
static uint32_t pressed_ids[8], pressed_count;
static cfx_keyboard keyboard;
static int display;

void cfx_log(const char* format, ...) {
    (void)format;
}

static void on_press(const cfx_hotkey* hotkey) {
    pressed_ids[pressed_count++ % 8] = hotkey->id;
}

static struct wl_proxy* object(const char* kind) {
    objects[object_count] = (struct wl_proxy){.kind = kind, .on_queue = true};
    return &objects[object_count++];
}

static struct wl_proxy* living(const char* kind) {
    for (int index = object_count; index-- > 0;) {
        if (strcmp(objects[index].kind, kind) == 0 && !objects[index].destroyed) {
            return &objects[index];
        }
    }

    return NULL;
}

static struct wl_event_queue* fake_create_queue(void* on) {
    CHECK(on == &display);
    queue.alive++;
    return &queue;
}

static void fake_queue_destroy(struct wl_event_queue* destroyed) {
    for (int index = 0; index < object_count; index++) {
        CHECK(objects[index].destroyed); /* libwayland asks for that order */
    }

    destroyed->alive--;
}

static void* fake_create_wrapper(void* proxy) {
    CHECK(proxy == &display);
    wrappers++;
    wrapper.on_queue = false;
    return &wrapper;
}

static void fake_wrapper_destroy(void* destroyed) {
    CHECK(destroyed == &wrapper);
    wrappers--;
}

static void fake_set_queue(struct wl_proxy* proxy, struct wl_event_queue* to) {
    CHECK(to == &queue);
    proxy->on_queue = true;
}

static int fake_dispatch(void* on, struct wl_event_queue* from) {
    CHECK(on == &display && from == &queue);

    if (events != NULL) {
        void (*arrived)(void) = events;
        events = NULL;
        arrived();
        return 1;
    }

    return dispatch_result;
}

static int fake_flush(void* on) {
    CHECK(on == &display);
    flushes++;
    return 0;
}

static void fake_marshal(struct wl_proxy* proxy, uint32_t opcode, ...) {
    CHECK((strcmp(proxy->kind, "keyboard") == 0 && opcode == KEYBOARD_RELEASE)
          || (strcmp(proxy->kind, "seat") == 0 && opcode == SEAT_RELEASE));
    proxy->requests++;
}

static struct wl_proxy* fake_constructor(struct wl_proxy* proxy, uint32_t opcode, const struct wl_interface* made, ...) {
    CHECK(proxy->on_queue); /* otherwise the game would get the events */

    if (made == wl.registry) {
        CHECK(proxy == &wrapper && opcode == DISPLAY_GET_REGISTRY);
        return object("registry");
    }

    CHECK(made == wl.keyboard && opcode == SEAT_GET_KEYBOARD);
    return object("keyboard");
}

static struct wl_proxy* fake_bind(struct wl_proxy* proxy, uint32_t opcode, const struct wl_interface* made,
                                  uint32_t version, ...) {
    CHECK(strcmp(proxy->kind, "registry") == 0 && opcode == REGISTRY_BIND && made == wl.seat && version <= SEAT_VERSION);
    return object("seat");
}

static int fake_add_listener(struct wl_proxy* proxy, void (**listener)(void), void* data) {
    (void)data;
    proxy->listener = listener;
    return 0;
}

static void fake_destroy(struct wl_proxy* proxy) {
    CHECK(!proxy->destroyed);
    proxy->destroyed = true;
}

/* A keymap with a German layout, as libxkbcommon would answer for it. */
static void* fake_keymap(void* context, const char* text, int format, int flags) {
    (void)context;
    (void)format;
    (void)flags;
    return strcmp(text, "german") == 0 ? &keyboard : NULL;
}

static void fake_unref(void* keymap) {
    CHECK(keymap == &keyboard);
}

static uint32_t fake_layouts(void* keymap) {
    (void)keymap;
    return 1;
}

static uint32_t fake_layouts_for_key(void* keymap, uint32_t keycode) {
    (void)keymap;
    return keycode == 52 || keycode == 29 || keycode == 64 || keycode == 95 ? 1 : 0;
}

static int fake_syms(void* keymap, uint32_t keycode, uint32_t layout, uint32_t level, const uint32_t** syms) {
    static const uint32_t y = 'y', z = 'z', alt = 0xffe9, f11 = 0xffc8;
    (void)keymap;
    CHECK(layout == 0 && level < 2);
    *syms = keycode == 52 ? &y : keycode == 29 ? &z : keycode == 64 ? &alt : &f11;
    return 1;
}

#define SEND(kind, listener_type, event, ...) \
    ((const listener_type*)(void*)living(kind)->listener)->event(NULL, living(kind), __VA_ARGS__)

typedef struct {
    void (*global)(void*, struct wl_proxy*, uint32_t, const char*, uint32_t);
    void (*global_remove)(void*, struct wl_proxy*, uint32_t);
} registry_events;

typedef struct {
    void (*capabilities)(void*, struct wl_proxy*, uint32_t);
    void (*name)(void*, struct wl_proxy*, const char*);
} seat_events;

typedef struct {
    void (*keymap)(void*, struct wl_proxy*, uint32_t, int32_t, uint32_t);
    void (*enter)(void*, struct wl_proxy*, uint32_t, struct wl_proxy*, wl_array*);
    void (*leave)(void*, struct wl_proxy*, uint32_t, struct wl_proxy*);
    void (*key)(void*, struct wl_proxy*, uint32_t, uint32_t, uint32_t, uint32_t);
    void (*modifiers)(void*, struct wl_proxy*, uint32_t, uint32_t, uint32_t, uint32_t, uint32_t);
    void (*repeat_info)(void*, struct wl_proxy*, int32_t, int32_t);
} keyboard_events;

static void globals(void) {
    SEND("registry", registry_events, global, 1, "wl_compositor", 6);
    SEND("registry", registry_events, global, 7, "wl_seat", 9);
    SEND("registry", registry_events, global, 8, "wl_seat", 9); /* a second one: one is enough */
}

static void has_keyboard(void) {
    SEND("seat", seat_events, name, "seat0");
    SEND("seat", seat_events, capabilities, 1 | SEAT_HAS_KEYBOARD);
    SEND("seat", seat_events, capabilities, 1 | SEAT_HAS_KEYBOARD);
}

static void no_keyboard(void) {
    SEND("seat", seat_events, capabilities, 1);
}

static void seat_goes(void) {
    SEND("registry", registry_events, global_remove, 8);
    CHECK(living("seat") != NULL);
    SEND("registry", registry_events, global_remove, 7);
}

static void send_keymap(const char* text, uint32_t size) {
    int fd = memfd_create("keymap", 0);
    CHECK(write(fd, text, size) == (ssize_t)size);
    SEND("keyboard", keyboard_events, keymap, KEYMAP_XKB_V1, fd, size);
    CHECK(close(fd) != 0); /* it is the reader's to close */
}

static void german(void) {
    send_keymap("german", sizeof("german"));
}

static void unterminated(void) {
    send_keymap("german", sizeof("german") - 1);
}

static void enter_with_alt(void) {
    uint32_t held[] = {56};
    wl_array keys = {.size = sizeof(held), .data = held};
    SEND("keyboard", keyboard_events, enter, 1, NULL, &keys);
    SEND("keyboard", keyboard_events, modifiers, 1, 8, 0, 0, 0);
    SEND("keyboard", keyboard_events, repeat_info, 25, 600);
}

static void leave(void) {
    SEND("keyboard", keyboard_events, leave, 1, NULL);
}

static uint32_t next_key;

static void tap(void) {
    SEND("keyboard", keyboard_events, key, 1, 0, next_key, 1);
    SEND("keyboard", keyboard_events, key, 2, 80, next_key, 0);
}

static void arrive(void (*what)(void)) {
    events = what;
    cfx_wayland_step(&keyboard, on_press);
    CHECK(events == NULL);
}

static uint32_t tapped(uint32_t key) {
    uint32_t before = pressed_count;
    next_key = key;
    arrive(tap);
    return pressed_count == before ? 0 : pressed_ids[(pressed_count - 1) % 8];
}

static void start(void) {
    const cfx_hotkeys wanted = {.count = 2, .hotkeys = {{1, 0, 0xffc8, 87}, {2, CFX_MODIFIER_ALT, 'z', 44}}};

    object_count = wrappers = flushes = dispatch_result = 0;
    queue.alive = 0;
    pressed_count = 0;
    events = NULL;
    memset(&keyboard, 0, sizeof(keyboard));
    cfx_keyboard_set_hotkeys(&keyboard, &wanted);
    CHECK(cfx_wayland_start(&display));
    CHECK(wrappers == 0 && queue.alive == 1);
}

static void test_a_keyboard_of_its_own(void) {
    start();
    CHECK(cfx_wayland_status() == CFX_KEYS_STARTING);
    arrive(globals);
    arrive(has_keyboard);
    CHECK(object_count == 3); /* registry, one seat, one keyboard */
    CHECK(cfx_wayland_status() == CFX_KEYS_READING);

    /* Before a keymap came the positions count. */
    CHECK(tapped(87) == 1);
    arrive(unterminated);
    CHECK(!keyboard.mapped);
    arrive(german);
    CHECK(keyboard.mapped);

    arrive(enter_with_alt);
    CHECK(tapped(44) == 0);
    CHECK(tapped(21) == 2); /* the key that says Z */
    arrive(leave);
    CHECK(tapped(21) == 0);
    CHECK(tapped(87) == 1);

    int before = flushes;
    cfx_wayland_step(&keyboard, on_press);
    CHECK(flushes == before); /* nothing arrived, nothing is done */

    cfx_wayland_stop(true);
    CHECK(queue.alive == 0);
    CHECK(objects[1].requests == 1 && objects[2].requests == 1); /* the compositor is told */
}

static void test_keyboards_and_seats_that_go(void) {
    start();
    arrive(globals);
    arrive(has_keyboard);
    arrive(enter_with_alt);
    arrive(no_keyboard);
    CHECK(living("keyboard") == NULL && cfx_keyboard_modifiers(&keyboard) == 0);
    arrive(has_keyboard);
    CHECK(living("keyboard") != NULL);
    arrive(seat_goes);
    CHECK(living("keyboard") == NULL && living("seat") == NULL);
    arrive(globals);
    arrive(has_keyboard);
    CHECK(tapped(87) == 1);
    cfx_wayland_stop(true);
    CHECK(queue.alive == 0);
}

static void test_a_connection_that_breaks_or_is_gone(void) {
    start();
    arrive(globals);
    dispatch_result = -1;
    cfx_wayland_step(&keyboard, on_press);
    CHECK(cfx_wayland_status() == CFX_KEYS_FAILED);
    cfx_wayland_stop(true);

    start();
    arrive(globals);
    int before = flushes;
    cfx_wayland_stop(false);
    CHECK(flushes == before && living("seat") != NULL && queue.alive == 1); /* nothing was touched */
    cfx_wayland_step(&keyboard, on_press);

    CHECK(!cfx_wayland_start(NULL));
    CHECK(cfx_wayland_status() == CFX_KEYS_FAILED);
}

int main(void) {
    wl.create_wrapper = fake_create_wrapper;
    wl.wrapper_destroy = fake_wrapper_destroy;
    wl.set_queue = fake_set_queue;
    wl.create_queue = fake_create_queue;
    wl.queue_destroy = fake_queue_destroy;
    wl.dispatch_queue_pending = fake_dispatch;
    wl.flush = fake_flush;
    wl.marshal = fake_marshal;
    wl.marshal_constructor = fake_constructor;
    wl.marshal_constructor_versioned = fake_bind;
    wl.add_listener = fake_add_listener;
    wl.destroy = fake_destroy;
    wl.registry = (const struct wl_interface*)(void*)&interfaces[0];
    wl.seat = (const struct wl_interface*)(void*)&interfaces[1];
    wl.keyboard = (const struct wl_interface*)(void*)&interfaces[2];
    xkb.tried = true;
    xkb.context = &keyboard;
    xkb.keymap_new_from_string = fake_keymap;
    xkb.keymap_unref = fake_unref;
    xkb.num_layouts = fake_layouts;
    xkb.num_layouts_for_key = fake_layouts_for_key;
    xkb.syms_by_level = fake_syms;

    test_a_keyboard_of_its_own();
    test_keyboards_and_seats_that_go();
    test_a_connection_that_breaks_or_is_gone();
    return failures == 0 ? 0 : 1;
}
