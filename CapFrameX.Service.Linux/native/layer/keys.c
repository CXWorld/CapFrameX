#define _GNU_SOURCE
#include "keys.h"

#include <dlfcn.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#include "hotkeys.h"
#include "keys_wayland.h"
#include "keys_x11.h"
#include "link.h"

#define MAX_SURFACES 16u
#define STEP_INTERVAL_NS 4000000ull /* 250 looks per second are enough for a hand */

typedef struct {
    VkInstance instance;
    VkSurfaceKHR surface;
    uint32_t window_system; /* CFX_WINDOW_SYSTEM_* */
    uint32_t window;
    bool used; /* the program presents to it, or did */
    void* wayland_display;
    char x11_display[64]; /* empty: $DISPLAY */
} known_surface;

static struct {
    known_surface surfaces[MAX_SURFACES];
    uint32_t surface_count;
    cfx_keyboard keyboard;
    cfx_hotkeys wanted;
    uint32_t reading; /* CFX_WINDOW_SYSTEM_* of the running reader; OTHER: none runs */
    bool gave_up;     /* the reader for what the program shows cannot run */
    bool elsewhere;   /* it presents to a surface that is no window of a system known here */
    bool x11_tried;   /* for a Wayland surface of gamescope's layer: the X11 window was looked for */
    pid_t owner;
    uint64_t now_ns;
    uint64_t next_step_ns;
    cfx_hotkey_state reported; /* what the daemon was told last */

    /* Kept until the step that read them is done: sending one may end the connection to the daemon,
     * and with it the reader. */
    cfx_hotkey_press presses[CFX_MAX_HOTKEYS];
    uint32_t press_count;
} keys;

static void report(uint32_t state, uint32_t window_system) {
    if (keys.reported.state != state || keys.reported.window_system != window_system) {
        keys.reported = (cfx_hotkey_state){.state = state, .window_system = window_system};
        cfx_link_send_hotkey_state(&keys.reported);
    }
}

static void stop_reading(bool own) {
    if (keys.reading == CFX_WINDOW_SYSTEM_X11) {
        cfx_x11_stop(own);
    } else if (keys.reading == CFX_WINDOW_SYSTEM_WAYLAND) {
        cfx_wayland_stop(own);
    }

    keys.reading = CFX_WINDOW_SYSTEM_OTHER;
    keys.gave_up = false;
    keys.next_step_ns = 0;
    memset(&keys.keyboard, 0, sizeof(keys.keyboard));
}

static void on_pressed(const cfx_hotkey* hotkey) {
    cfx_log("hotkeys: pressed %u+0x%x", hotkey->modifiers, hotkey->keysym);

    if (keys.press_count < CFX_MAX_HOTKEYS) {
        keys.presses[keys.press_count++] = (cfx_hotkey_press){.hotkey = *hotkey, .pressed_ns = keys.now_ns};
    }
}

/* The surface the program presented to last: what somebody in front of it looks at. */
static known_surface* shown(void) {
    for (uint32_t index = keys.surface_count; index-- > 0;) {
        if (keys.surfaces[index].used) {
            return &keys.surfaces[index];
        }
    }

    return NULL;
}

/* Whether one reader serves both: two X11 windows on one display. */
static bool read_together(const known_surface* surface, const known_surface* other) {
    return surface->window_system == CFX_WINDOW_SYSTEM_X11 && other->window_system == CFX_WINDOW_SYSTEM_X11
        && strcmp(surface->x11_display, other->x11_display) == 0;
}

static void start_reading(void) {
    known_surface* surface = shown();

    if (surface == NULL) {
        if (keys.elsewhere) {
            report(CFX_HOTKEYS_FAILED, CFX_WINDOW_SYSTEM_OTHER);
        }

        return;
    }

    bool started = false;

    keys.owner = getpid();
    cfx_keyboard_set_hotkeys(&keys.keyboard, &keys.wanted);

    if (surface->window_system == CFX_WINDOW_SYSTEM_X11) {
        started = cfx_x11_start(surface->x11_display[0] != '\0' ? surface->x11_display : NULL);

        for (uint32_t index = 0; started && index < keys.surface_count; index++) {
            if (keys.surfaces[index].used && read_together(&keys.surfaces[index], surface)) {
                cfx_x11_add_window(keys.surfaces[index].window);
            }
        }
    } else if (surface->window_system == CFX_WINDOW_SYSTEM_WAYLAND && !keys.x11_tried
               && getenv("DISPLAY") != NULL && cfx_wayland_is_gamescope(surface->wayland_display)) {
        /* Below gamescope's layer: the program made an X11 surface, which that layer turned into one
         * on a connection of its own, and that one gets no keys. Its X11 window does. */
        keys.x11_tried = true;
        started = cfx_x11_start(NULL);

        if (started) {
            cfx_log("hotkeys: a surface of gamescope's layer; the keys are looked for at the X11 window of this process");
            cfx_x11_find_windows_of((int32_t)getpid());
            keys.reading = CFX_WINDOW_SYSTEM_X11;
            keys.next_step_ns = 0;
            return;
        }
    }

    if (!started && surface->window_system == CFX_WINDOW_SYSTEM_WAYLAND) {
        started = cfx_wayland_start(surface->wayland_display);
    }

    if (started) {
        keys.reading = surface->window_system;
        keys.next_step_ns = 0;
    } else {
        keys.gave_up = true;
        report(CFX_HOTKEYS_FAILED, surface->window_system);
    }
}

/* ---- surfaces ------------------------------------------------------------------------------- */

static known_surface* remember(VkInstance instance, VkSurfaceKHR surface, uint32_t window_system) {
    if (keys.surface_count == MAX_SURFACES) {
        return NULL;
    }

    known_surface* added = &keys.surfaces[keys.surface_count++];

    *added = (known_surface){.instance = instance, .surface = surface, .window_system = window_system};
    return added;
}

void cfx_keys_x11_surface(VkInstance instance, VkSurfaceKHR surface, void* xlib_display, uint32_t window) {
    known_surface* added = remember(instance, surface, CFX_WINDOW_SYSTEM_X11);

    if (added == NULL) {
        return;
    }

    added->window = window;

    if (xlib_display != NULL) {
        /* Which display that is, in case it is not the one of $DISPLAY. The program has the library. */
        void* library = dlopen("libX11.so.6", RTLD_LAZY | RTLD_NOLOAD);

        if (library != NULL) {
            char* (*display_string)(void*);

            *(void**)&display_string = dlsym(library, "XDisplayString");

            const char* name = display_string != NULL ? display_string(xlib_display) : NULL;

            if (name != NULL && strlen(name) < sizeof(added->x11_display)) {
                strcpy(added->x11_display, name);
            }

            dlclose(library);
        }
    }
}

void cfx_keys_wayland_surface(VkInstance instance, VkSurfaceKHR surface, void* display) {
    known_surface* added = remember(instance, surface, CFX_WINDOW_SYSTEM_WAYLAND);

    if (added != NULL) {
        added->wayland_display = display;
    }
}

static void forget(uint32_t index, bool window_lives) {
    known_surface gone = keys.surfaces[index];

    memmove(&keys.surfaces[index], &keys.surfaces[index + 1],
            (--keys.surface_count - index) * sizeof(keys.surfaces[0]));

    if (!gone.used) {
        return;
    }

    const known_surface* left = shown();

    if (left != NULL && read_together(left, &gone)) {
        cfx_x11_remove_window(gone.window);
    } else if (keys.reading == gone.window_system) {
        /* The next window starts a new reader, on whatever connection that one is. */
        stop_reading(window_lives);
    }

    if (left == NULL) {
        keys.gave_up = false;
        report(CFX_HOTKEYS_UNREAD, CFX_WINDOW_SYSTEM_OTHER);
    }
}

void cfx_keys_surface_destroyed(VkSurfaceKHR surface) {
    for (uint32_t index = 0; index < keys.surface_count; index++) {
        if (keys.surfaces[index].surface == surface) {
            forget(index, true);
            return;
        }
    }
}

void cfx_keys_instance_destroyed(VkInstance instance) {
    for (uint32_t index = keys.surface_count; index-- > 0;) {
        if (keys.surfaces[index].instance == instance) {
            /* The program should have destroyed it. What it belongs to may be gone already. */
            forget(index, keys.surfaces[index].window_system == CFX_WINDOW_SYSTEM_X11);
        }
    }
}

void cfx_keys_surface_used(VkSurfaceKHR surface) {
    for (uint32_t index = 0; index < keys.surface_count; index++) {
        known_surface* found = &keys.surfaces[index];

        if (found->surface != surface) {
            continue;
        }

        if (found->used) {
            return;
        }

        const known_surface* before = shown();

        if (before != NULL && read_together(before, found) && !keys.gave_up) {
            cfx_x11_add_window(found->window);
        } else {
            stop_reading(true); /* the next tick starts with what is shown then */
            keys.x11_tried = false;
        }

        found->used = true;
        return;
    }

    keys.elsewhere = true;
}

/* ---- hotkeys -------------------------------------------------------------------------------- */

void cfx_keys_set_hotkeys(const cfx_hotkeys* hotkeys) {
    keys.wanted = *hotkeys;

    if (hotkeys->count == 0) {
        stop_reading(true);
        keys.x11_tried = false;
        memset(&keys.reported, 0, sizeof(keys.reported)); /* whoever asks next is told again */
        return;
    }

    cfx_keyboard_set_hotkeys(&keys.keyboard, hotkeys);
}

void cfx_keys_forked(void) {
    stop_reading(false);
    keys.wanted.count = 0;
    memset(&keys.reported, 0, sizeof(keys.reported));
}

bool cfx_keys_wanted(void) {
    return keys.wanted.count > 0;
}

void cfx_keys_tick(uint64_t now_ns) {
    if (now_ns < keys.next_step_ns) {
        return;
    }

    keys.now_ns = now_ns;
    keys.next_step_ns = now_ns + STEP_INTERVAL_NS;

    if (keys.reading == CFX_WINDOW_SYSTEM_OTHER) {
        if (!keys.gave_up) {
            start_reading();
        }

        return;
    }

    cfx_keys_status status;

    if (keys.reading == CFX_WINDOW_SYSTEM_X11) {
        if (cfx_x11_step(&keys.keyboard, on_pressed)) {
            keys.next_step_ns = 0; /* an answer is on its way: look again after the next present */
        }

        status = cfx_x11_status();
    } else {
        cfx_wayland_step(&keys.keyboard, on_pressed);
        status = cfx_wayland_status();
    }

    uint32_t presses = keys.press_count;

    keys.press_count = 0;

    for (uint32_t index = 0; index < presses; index++) {
        cfx_link_send_hotkey_press(&keys.presses[index]);
    }

    if (keys.reading == CFX_WINDOW_SYSTEM_OTHER) {
        return;
    }

    if (status == CFX_KEYS_FAILED && keys.x11_tried && keys.reading == CFX_WINDOW_SYSTEM_X11
        && shown() != NULL && shown()->window_system == CFX_WINDOW_SYSTEM_WAYLAND) {
        /* No X11 window of its own: a Wayland program in gamescope, which gets its keys on its Wayland
         * surface. Whether the process talks to an X server tells nothing: in gamescope a Wayland
         * vkcube has a connection to one as well. */
        stop_reading(true);
    } else if (status == CFX_KEYS_FAILED) {
        uint32_t window_system = keys.reading;

        stop_reading(true);
        keys.gave_up = true;
        report(CFX_HOTKEYS_FAILED, window_system);
    } else if (status == CFX_KEYS_READING) {
        report(CFX_HOTKEYS_READ, keys.reading);
    }
}

void cfx_keys_close(void) {
    /* Only what cannot touch the program's objects, which may be gone by now. */
    stop_reading(keys.reading == CFX_WINDOW_SYSTEM_X11 && getpid() == keys.owner);
    memset(&keys, 0, sizeof(keys));
}
