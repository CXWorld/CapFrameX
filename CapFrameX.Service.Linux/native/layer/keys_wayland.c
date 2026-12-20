#define _GNU_SOURCE
#include "keys_wayland.h"

#include <dlfcn.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>
#include <stdlib.h>
#include <sys/mman.h>
#include <sys/socket.h>
#include <sys/un.h>
#include <unistd.h>

#include "link.h"

/*
 * What of libwayland-client and libxkbcommon this uses. Both are loaded when they are needed: a
 * program with a Wayland window has the first already, and without the second the keys count by
 * their position. The requests go through the functions every version of the library has.
 */
struct wl_proxy;
struct wl_event_queue;
struct wl_interface;

typedef struct {
    size_t size, allocated;
    void* data;
} wl_array;

enum {
    DISPLAY_GET_REGISTRY = 1,
    REGISTRY_BIND = 0,
    SEAT_GET_KEYBOARD = 1,
    SEAT_RELEASE = 3,     /* since version 5 */
    KEYBOARD_RELEASE = 0, /* since version 3 */
    SEAT_VERSION = 5,     /* the highest this knows the events of */
    SEAT_HAS_KEYBOARD = 2,
    KEYMAP_XKB_V1 = 1,
    KEY_PRESSED = 1,
};

static struct {
    void* (*create_wrapper)(void* proxy);
    void (*wrapper_destroy)(void* wrapper);
    void (*set_queue)(struct wl_proxy* proxy, struct wl_event_queue* queue);
    struct wl_event_queue* (*create_queue)(void* display);
    void (*queue_destroy)(struct wl_event_queue* queue);
    int (*dispatch_queue_pending)(void* display, struct wl_event_queue* queue);
    int (*flush)(void* display);
    int (*get_fd)(void* display);
    void (*marshal)(struct wl_proxy* proxy, uint32_t opcode, ...);
    struct wl_proxy* (*marshal_constructor)(struct wl_proxy* proxy, uint32_t opcode,
                                            const struct wl_interface* interface, ...);
    struct wl_proxy* (*marshal_constructor_versioned)(struct wl_proxy* proxy, uint32_t opcode,
                                                      const struct wl_interface* interface, uint32_t version, ...);
    int (*add_listener)(struct wl_proxy* proxy, void (**implementation)(void), void* data);
    void (*destroy)(struct wl_proxy* proxy);
    const struct wl_interface* registry;
    const struct wl_interface* seat;
    const struct wl_interface* keyboard;
} wl;

static struct {
    bool tried;
    void* context;
    void* (*context_new)(int flags);
    void* (*keymap_new_from_string)(void* context, const char* text, int format, int flags);
    void (*keymap_unref)(void* keymap);
    uint32_t (*num_layouts_for_key)(void* keymap, uint32_t keycode);
    uint32_t (*num_layouts)(void* keymap);
    int (*syms_by_level)(void* keymap, uint32_t keycode, uint32_t layout, uint32_t level, const uint32_t** syms);
} xkb;

static struct {
    void* display;
    struct wl_event_queue* queue;
    struct wl_proxy* registry;
    struct wl_proxy* seat;
    uint32_t seat_name;
    uint32_t seat_version;
    struct wl_proxy* keyboard;
    cfx_keys_status status;

    /* Where the listeners leave what they hear; only set while a step runs. */
    cfx_keyboard* keys;
    void (*pressed)(const cfx_hotkey* hotkey);
} wayland;

static bool load(void) {
    if (wl.create_wrapper != NULL) {
        return true;
    }

    void* library = dlopen("libwayland-client.so.0", RTLD_LAZY | RTLD_LOCAL);

    if (library == NULL) {
        return false;
    }

    void* create_wrapper = dlsym(library, "wl_proxy_create_wrapper");

    *(void**)&wl.wrapper_destroy = dlsym(library, "wl_proxy_wrapper_destroy");
    *(void**)&wl.set_queue = dlsym(library, "wl_proxy_set_queue");
    *(void**)&wl.create_queue = dlsym(library, "wl_display_create_queue");
    *(void**)&wl.queue_destroy = dlsym(library, "wl_event_queue_destroy");
    *(void**)&wl.dispatch_queue_pending = dlsym(library, "wl_display_dispatch_queue_pending");
    *(void**)&wl.flush = dlsym(library, "wl_display_flush");
    *(void**)&wl.get_fd = dlsym(library, "wl_display_get_fd");
    *(void**)&wl.marshal = dlsym(library, "wl_proxy_marshal");
    *(void**)&wl.marshal_constructor = dlsym(library, "wl_proxy_marshal_constructor");
    *(void**)&wl.marshal_constructor_versioned = dlsym(library, "wl_proxy_marshal_constructor_versioned");
    *(void**)&wl.add_listener = dlsym(library, "wl_proxy_add_listener");
    *(void**)&wl.destroy = dlsym(library, "wl_proxy_destroy");
    wl.registry = dlsym(library, "wl_registry_interface");
    wl.seat = dlsym(library, "wl_seat_interface");
    wl.keyboard = dlsym(library, "wl_keyboard_interface");

    if (create_wrapper == NULL || wl.wrapper_destroy == NULL || wl.set_queue == NULL || wl.create_queue == NULL
        || wl.queue_destroy == NULL || wl.dispatch_queue_pending == NULL || wl.flush == NULL || wl.get_fd == NULL
        || wl.marshal == NULL
        || wl.marshal_constructor == NULL || wl.marshal_constructor_versioned == NULL || wl.add_listener == NULL
        || wl.destroy == NULL || wl.registry == NULL || wl.seat == NULL || wl.keyboard == NULL) {
        dlclose(library);
        return false;
    }

    *(void**)&wl.create_wrapper = create_wrapper;
    return true;
}

static bool load_xkb(void) {
    if (!xkb.tried) {
        void* library = dlopen("libxkbcommon.so.0", RTLD_LAZY | RTLD_LOCAL);

        xkb.tried = true;

        if (library != NULL) {
            *(void**)&xkb.context_new = dlsym(library, "xkb_context_new");
            *(void**)&xkb.keymap_new_from_string = dlsym(library, "xkb_keymap_new_from_string");
            *(void**)&xkb.keymap_unref = dlsym(library, "xkb_keymap_unref");
            *(void**)&xkb.num_layouts = dlsym(library, "xkb_keymap_num_layouts");
            *(void**)&xkb.num_layouts_for_key = dlsym(library, "xkb_keymap_num_layouts_for_key");
            *(void**)&xkb.syms_by_level = dlsym(library, "xkb_keymap_key_get_syms_by_level");

            if (xkb.context_new != NULL && xkb.keymap_new_from_string != NULL && xkb.keymap_unref != NULL
                && xkb.num_layouts != NULL && xkb.num_layouts_for_key != NULL && xkb.syms_by_level != NULL) {
                /* 1 | 2: no include paths, no environment. A compositor's keymap is complete. */
                xkb.context = xkb.context_new(1 | 2);
            }
        }
    }

    return xkb.context != NULL;
}

/* ---- keyboard ------------------------------------------------------------------------------ */

static void take_keymap(const char* text) {
    void* keymap = load_xkb() ? xkb.keymap_new_from_string(xkb.context, text, KEYMAP_XKB_V1, 0) : NULL;

    cfx_keyboard_begin_map(wayland.keys);

    if (keymap == NULL) {
        cfx_log("hotkeys: no use of the keymap, keys count by their position");
        cfx_keyboard_end_map(wayland.keys, 0);
        return;
    }

    uint32_t groups = xkb.num_layouts(keymap);

    for (uint32_t key = 0; key < CFX_KEY_COUNT; key++) {
        uint32_t own = xkb.num_layouts_for_key(keymap, key + CFX_XKB_OFFSET);

        for (uint32_t group = 0; own > 0 && group < groups && group < CFX_KEY_GROUPS; group++) {
            for (uint32_t level = 0; level < CFX_KEY_LEVELS; level++) {
                /* A key with fewer layouts than the keymap is the same on the others. */
                const uint32_t* keysyms;
                int count = xkb.syms_by_level(keymap, key + CFX_XKB_OFFSET, group < own ? group : 0, level, &keysyms);

                if (count > 0) {
                    cfx_keyboard_set_keysym(wayland.keys, key, group, level, keysyms[0]);
                }
            }
        }
    }

    cfx_keyboard_end_map(wayland.keys, groups);
    xkb.keymap_unref(keymap);
}

static void on_keymap(void* data, struct wl_proxy* keyboard, uint32_t format, int32_t fd, uint32_t size) {
    (void)data;
    (void)keyboard;

    if (format == KEYMAP_XKB_V1 && size > 0) {
        char* text = mmap(NULL, size, PROT_READ, MAP_PRIVATE, fd, 0);

        if (text != MAP_FAILED) {
            /* Zero-terminated by the protocol; one that is not would be read beyond its end. */
            if (text[size - 1] == '\0') {
                take_keymap(text);
            }

            munmap(text, size);
        }
    }

    close(fd);
}

static void on_enter(void* data, struct wl_proxy* keyboard, uint32_t serial, struct wl_proxy* surface, wl_array* keys) {
    (void)data;
    (void)keyboard;
    (void)serial;
    (void)surface;
    cfx_keyboard_release_all(wayland.keys);

    for (size_t index = 0; index < keys->size / sizeof(uint32_t); index++) {
        cfx_keyboard_hold(wayland.keys, ((const uint32_t*)keys->data)[index]);
    }

    cfx_log("hotkeys: the Wayland window has the focus");
}

static void on_leave(void* data, struct wl_proxy* keyboard, uint32_t serial, struct wl_proxy* surface) {
    (void)data;
    (void)keyboard;
    (void)serial;
    (void)surface;
    cfx_keyboard_release_all(wayland.keys);
    cfx_log("hotkeys: the Wayland window does not have the focus");
}

static void on_key(void* data, struct wl_proxy* keyboard, uint32_t serial, uint32_t time, uint32_t key, uint32_t state) {
    (void)data;
    (void)keyboard;
    (void)serial;
    (void)time;

    uint32_t modifiers = cfx_keyboard_modifiers(wayland.keys);

    if (cfx_keyboard_key(wayland.keys, key, state == KEY_PRESSED)) {
        const cfx_hotkey* hotkey = cfx_keyboard_match(wayland.keys, key, modifiers);

        if (hotkey != NULL) {
            wayland.pressed(hotkey);
        }
    }
}

static void on_modifiers(void* data, struct wl_proxy* keyboard, uint32_t serial, uint32_t depressed, uint32_t latched,
                         uint32_t locked, uint32_t group) {
    (void)data;
    (void)keyboard;
    (void)serial;
    (void)depressed;
    (void)latched;
    (void)locked;
    cfx_keyboard_set_group(wayland.keys, group);
}

static void on_repeat_info(void* data, struct wl_proxy* keyboard, int32_t rate, int32_t delay) {
    (void)data;
    (void)keyboard;
    (void)rate;
    (void)delay;
}

static const struct {
    void (*keymap)(void*, struct wl_proxy*, uint32_t, int32_t, uint32_t);
    void (*enter)(void*, struct wl_proxy*, uint32_t, struct wl_proxy*, wl_array*);
    void (*leave)(void*, struct wl_proxy*, uint32_t, struct wl_proxy*);
    void (*key)(void*, struct wl_proxy*, uint32_t, uint32_t, uint32_t, uint32_t);
    void (*modifiers)(void*, struct wl_proxy*, uint32_t, uint32_t, uint32_t, uint32_t, uint32_t);
    void (*repeat_info)(void*, struct wl_proxy*, int32_t, int32_t);
} keyboard_listener = {on_keymap, on_enter, on_leave, on_key, on_modifiers, on_repeat_info};

static void drop_keyboard(void) {
    if (wayland.keyboard != NULL) {
        if (wayland.seat_version >= 3) {
            wl.marshal(wayland.keyboard, KEYBOARD_RELEASE);
        }

        wl.destroy(wayland.keyboard);
        wayland.keyboard = NULL;
    }
}

/* ---- seat and registry ----------------------------------------------------------------------- */

static void on_capabilities(void* data, struct wl_proxy* seat, uint32_t capabilities) {
    (void)data;

    if ((capabilities & SEAT_HAS_KEYBOARD) == 0) {
        drop_keyboard();
        cfx_keyboard_release_all(wayland.keys);
    } else if (wayland.keyboard == NULL) {
        wayland.keyboard = wl.marshal_constructor(seat, SEAT_GET_KEYBOARD, wl.keyboard, NULL);

        if (wayland.keyboard != NULL) {
            wl.add_listener(wayland.keyboard, (void (**)(void))&keyboard_listener, NULL);
            wayland.status = CFX_KEYS_READING;
        }
    }
}

static void on_seat_name(void* data, struct wl_proxy* seat, const char* name) {
    (void)data;
    (void)seat;
    (void)name;
}

static const struct {
    void (*capabilities)(void*, struct wl_proxy*, uint32_t);
    void (*name)(void*, struct wl_proxy*, const char*);
} seat_listener = {on_capabilities, on_seat_name};

static void drop_seat(void) {
    drop_keyboard();

    if (wayland.seat != NULL) {
        if (wayland.seat_version >= 5) {
            wl.marshal(wayland.seat, SEAT_RELEASE);
        }

        wl.destroy(wayland.seat);
        wayland.seat = NULL;
    }
}

static void on_global(void* data, struct wl_proxy* registry, uint32_t name, const char* interface, uint32_t version) {
    (void)data;

    if (wayland.seat != NULL || strcmp(interface, "wl_seat") != 0) {
        return;
    }

    wayland.seat_name = name;
    wayland.seat_version = version < SEAT_VERSION ? version : SEAT_VERSION;
    wayland.seat = wl.marshal_constructor_versioned(registry, REGISTRY_BIND, wl.seat, wayland.seat_version, name,
                                                    "wl_seat", wayland.seat_version, NULL);

    if (wayland.seat != NULL) {
        wl.add_listener(wayland.seat, (void (**)(void))&seat_listener, NULL);
    }
}

static void on_global_remove(void* data, struct wl_proxy* registry, uint32_t name) {
    (void)data;
    (void)registry;

    if (wayland.seat != NULL && name == wayland.seat_name) {
        drop_seat();
        cfx_keyboard_release_all(wayland.keys);
    }
}

static const struct {
    void (*global)(void*, struct wl_proxy*, uint32_t, const char*, uint32_t);
    void (*global_remove)(void*, struct wl_proxy*, uint32_t);
} registry_listener = {on_global, on_global_remove};

/* ---- the reader ------------------------------------------------------------------------------ */

static void fail(const char* reason) {
    cfx_log("hotkeys: the keys of this Wayland window cannot be read: %s", reason);
    wayland.status = CFX_KEYS_FAILED;
}

bool cfx_wayland_is_gamescope(void* display) {
    const char* name = getenv("GAMESCOPE_WAYLAND_DISPLAY");
    struct sockaddr_un peer;
    socklen_t length = sizeof(peer);

    if (name == NULL || name[0] == '\0' || display == NULL || !load()) {
        return false;
    }

    memset(&peer, 0, sizeof(peer));

    if (getpeername(wl.get_fd(display), (struct sockaddr*)&peer, &length) != 0 || peer.sun_family != AF_UNIX) {
        return false;
    }

    /* A path, or a name in $XDG_RUNTIME_DIR. */
    const char* last = strrchr(peer.sun_path, '/');
    const char* base = last != NULL ? last + 1 : peer.sun_path;

    return strcmp(peer.sun_path, name) == 0 || strcmp(base, strrchr(name, '/') != NULL ? strrchr(name, '/') + 1 : name) == 0;
}

bool cfx_wayland_start(void* display) {
    memset(&wayland, 0, sizeof(wayland));

    if (display == NULL || !load()) {
        fail("there is no libwayland-client.so.0");
        return false;
    }

    wayland.display = display;
    wayland.queue = wl.create_queue(display);

    /* What is created through the wrapper is on the layer's queue from its first event on. */
    struct wl_proxy* wrapper = wayland.queue != NULL ? wl.create_wrapper(display) : NULL;

    if (wrapper != NULL) {
        wl.set_queue(wrapper, wayland.queue);
        wayland.registry = wl.marshal_constructor(wrapper, DISPLAY_GET_REGISTRY, wl.registry, NULL);
        wl.wrapper_destroy(wrapper);
    }

    if (wayland.registry == NULL) {
        fail("no registry");
        cfx_wayland_stop(true);
        wayland.status = CFX_KEYS_FAILED;
        return false;
    }

    wl.add_listener(wayland.registry, (void (**)(void))&registry_listener, NULL);
    wl.flush(display);
    return true;
}

void cfx_wayland_stop(bool display_lives) {
    if (display_lives && wayland.display != NULL) {
        drop_seat();

        if (wayland.registry != NULL) {
            wl.destroy(wayland.registry);
        }

        if (wayland.queue != NULL) {
            wl.queue_destroy(wayland.queue);
        }

        wl.flush(wayland.display);
    }

    memset(&wayland, 0, sizeof(wayland));
}

void cfx_wayland_step(cfx_keyboard* keyboard, void (*pressed)(const cfx_hotkey* hotkey)) {
    if (wayland.display == NULL || wayland.status == CFX_KEYS_FAILED) {
        return;
    }

    wayland.keys = keyboard;
    wayland.pressed = pressed;

    int dispatched = wl.dispatch_queue_pending(wayland.display, wayland.queue);

    if (dispatched < 0) {
        fail("the connection to the compositor is broken");
    } else if (dispatched > 0) {
        wl.flush(wayland.display); /* the listeners may have asked for something */
    }
}

cfx_keys_status cfx_wayland_status(void) {
    return wayland.status;
}
