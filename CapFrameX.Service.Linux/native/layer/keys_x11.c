#define _GNU_SOURCE
#include "keys_x11.h"

#include <dlfcn.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include <sys/uio.h>
#include <unistd.h>

#include "link.h"

#define MAX_WINDOWS 8u
#define MAX_DEPTH 12u /* windows between one of the program and the root: itself, parents, frame */

/*
 * The few requests this needs, as they go over the wire (X11 protocol, XInput 2.2): libxcb is
 * loaded when it is needed and never linked, so a program without X11 does not get it, and building
 * the layer needs no X11 headers.
 */
enum {
    X_CHANGE_WINDOW_ATTRIBUTES = 2,
    X_QUERY_TREE = 15,
    X_INTERN_ATOM = 16,
    X_GET_PROPERTY = 20,
    XRES_QUERY_CLIENT_IDS = 4,
    XRES_LOCAL_CLIENT_PID = 2,
    ATOM_CARDINAL = 6,
    X_QUERY_POINTER = 38,
    X_GET_INPUT_FOCUS = 43,
    X_QUERY_KEYMAP = 44,
    X_QUERY_EXTENSION = 98,
    X_GET_KEYBOARD_MAPPING = 101,
    XI_SELECT_EVENTS = 46,
    XI_QUERY_VERSION = 47,

    EVENT_FOCUS_IN = 9,
    EVENT_FOCUS_OUT = 10,
    EVENT_DESTROY = 17,
    EVENT_REPARENT = 21,
    EVENT_MAPPING = 34,
    EVENT_GENERIC = 35,
    XI_RAW_KEY_PRESS = 13,
    XI_RAW_KEY_RELEASE = 14,
    XI_ALL_MASTER_DEVICES = 1,

    WINDOW_NONE = 0,
    WINDOW_POINTER_ROOT = 1,
};

#define XI_KEY_REPEAT (1u << 16)
#define ATTRIBUTE_EVENT_MASK (1u << 11)
#define STRUCTURE_AND_FOCUS ((1u << 17) | (1u << 21))

/* xcbext.h */
typedef struct {
    size_t count;
    void* extension;
    uint8_t opcode;
    uint8_t is_void;
} xcb_request;

#define XCB_REQUEST_CHECKED 1

static struct {
    void* (*connect)(const char* display, int* screen);
    void (*disconnect)(void* connection);
    int (*connection_has_error)(void* connection);
    const void* (*get_setup)(void* connection);
    unsigned int (*send_request)(void* connection, int flags, struct iovec* parts, const xcb_request* request);
    int (*flush)(void* connection);
    void* (*poll_for_event)(void* connection);
    int (*poll_for_reply)(void* connection, unsigned int sequence, void** reply, void** error);
    int (*get_file_descriptor)(void* connection);
} xcb;

/* The question whose answer is awaited. There is never more than one. */
typedef enum {
    ASKED_NOTHING,
    ASKED_EXTENSION,
    ASKED_VERSION,
    ASKED_MAPPING,
    ASKED_PARENT,         /* of the last window in the chain of window[subject] */
    ASKED_FOCUS,
    ASKED_FOCUS_PARENT,   /* of a focused window that is none of ours */
    ASKED_FOCUS_POINTER,  /* the focus follows the pointer */
    ASKED_GROUP,
    ASKED_HELD,
    ASKED_PID_ATOM,  /* _NET_WM_PID */
    ASKED_XRES,      /* the X-Resource extension */
    ASKED_TOPS,      /* the children of the root */
    ASKED_OWNER,     /* which process made tops[subject], by X-Resource */
    ASKED_PID,       /* _NET_WM_PID of tops[subject] */
} question;

typedef struct {
    uint32_t chain[MAX_DEPTH]; /* the window itself, its parents, the last one a child of the root */
    uint32_t depth;
    bool complete;
} x11_window;

static struct {
    void* connection;
    cfx_keys_status status;
    question asked;
    unsigned int sequence;
    uint32_t subject;

    uint8_t xinput;    /* the extension's major opcode, 0 before it is known */
    bool xinput_ready; /* the server agreed on a version */
    uint32_t root;
    uint8_t first_keycode;
    uint8_t keycodes;

    x11_window windows[MAX_WINDOWS];
    uint32_t window_count;

    bool mapping_stale;
    bool focus_stale;
    bool focused;
    bool listening; /* the server was asked for the keys */
    bool held_stale;
    uint8_t moved[CFX_KEY_COUNT]; /* went up or down since the question what is held */

    /* Looking for the windows of a process, instead of being told them. */
    int32_t pid;
    uint32_t pid_atom;
    uint8_t xres; /* the extension's major opcode; 0 when the server has none */
    bool xres_known;
    bool owner_asked; /* tops[next_top] was asked by X-Resource and did not answer with this process */
    bool tops_known;
    uint32_t tops[256];
    uint32_t top_count;
    uint32_t next_top;

    bool waiting; /* a press whose meaning depends on the active layout */
    uint32_t waiting_key;
    uint32_t waiting_modifiers;
} x11;

static bool load(void) {
    if (xcb.connect != NULL) {
        return true;
    }

    void* library = dlopen("libxcb.so.1", RTLD_LAZY | RTLD_LOCAL);

    if (library == NULL) {
        return false;
    }

    /* POSIX has functions come out of dlsym as object pointers; ISO C has no cast for that. */
    void* connect = dlsym(library, "xcb_connect");

    *(void**)&xcb.disconnect = dlsym(library, "xcb_disconnect");
    *(void**)&xcb.connection_has_error = dlsym(library, "xcb_connection_has_error");
    *(void**)&xcb.get_setup = dlsym(library, "xcb_get_setup");
    *(void**)&xcb.send_request = dlsym(library, "xcb_send_request");
    *(void**)&xcb.flush = dlsym(library, "xcb_flush");
    *(void**)&xcb.poll_for_event = dlsym(library, "xcb_poll_for_event");
    *(void**)&xcb.poll_for_reply = dlsym(library, "xcb_poll_for_reply");
    *(void**)&xcb.get_file_descriptor = dlsym(library, "xcb_get_file_descriptor");

    if (connect == NULL || xcb.disconnect == NULL || xcb.connection_has_error == NULL || xcb.get_setup == NULL
        || xcb.send_request == NULL || xcb.flush == NULL || xcb.poll_for_event == NULL
        || xcb.poll_for_reply == NULL || xcb.get_file_descriptor == NULL) {
        dlclose(library);
        return false;
    }

    *(void**)&xcb.connect = connect;
    return true;
}

static void fail(const char* reason) {
    cfx_log("hotkeys: the keys of this X11 window cannot be read: %s", reason);
    x11.status = CFX_KEYS_FAILED;
}

/* Sends a request of size bytes, a multiple of four. libxcb fills in its length and uses the two
 * vector entries before the one it is given. */
static unsigned int send_request(void* bytes, size_t size, bool answered) {
    struct iovec parts[4] = {[2] = {.iov_base = bytes, .iov_len = size}};
    const xcb_request request = {.count = 1, .opcode = *(uint8_t*)bytes, .is_void = answered ? 0 : 1};

    return xcb.send_request(x11.connection, answered ? XCB_REQUEST_CHECKED : 0, parts + 2, &request);
}

static void ask(question asked, void* bytes, size_t size) {
    x11.sequence = send_request(bytes, size, true);
    x11.asked = asked;
}

/* A request of its opcode and one window, or nothing. */
static void ask_window(question asked, uint8_t opcode, uint32_t window, bool has_window) {
    struct {
        uint8_t opcode, pad;
        uint16_t length;
        uint32_t window;
    } request = {.opcode = opcode, .window = window};

    ask(asked, &request, has_window ? 8 : 4);
}

/* Has the server say when the focus enters or leaves a window, and when it gets another parent. */
static void observe(uint32_t window) {
    struct {
        uint8_t opcode, pad;
        uint16_t length;
        uint32_t window, mask, value;
    } request = {.opcode = X_CHANGE_WINDOW_ATTRIBUTES,
                 .window = window,
                 .mask = ATTRIBUTE_EVENT_MASK,
                 .value = STRUCTURE_AND_FOCUS};

    send_request(&request, sizeof(request), false);
}

static void listen(bool to_keys) {
    struct {
        uint8_t opcode, minor;
        uint16_t length;
        uint32_t window;
        uint16_t masks, pad;
        uint16_t device, mask_length;
        uint32_t mask;
    } request = {.opcode = x11.xinput,
                 .minor = XI_SELECT_EVENTS,
                 .window = x11.root,
                 .masks = 1,
                 .device = XI_ALL_MASTER_DEVICES,
                 .mask_length = 1,
                 .mask = to_keys ? (1u << XI_RAW_KEY_PRESS) | (1u << XI_RAW_KEY_RELEASE) : 0};

    send_request(&request, sizeof(request), false);
    x11.listening = to_keys;
}

static uint32_t u32(const uint8_t* bytes, size_t offset) {
    uint32_t value;
    memcpy(&value, bytes + offset, sizeof(value));
    return value;
}

static uint16_t u16(const uint8_t* bytes, size_t offset) {
    uint16_t value;
    memcpy(&value, bytes + offset, sizeof(value));
    return value;
}

/* Whether a window is one of the program's, or around one of them. */
static bool is_ours(uint32_t window) {
    for (uint32_t index = 0; index < x11.window_count; index++) {
        for (uint32_t depth = 0; depth < x11.windows[index].depth; depth++) {
            if (x11.windows[index].chain[depth] == window) {
                return true;
            }
        }
    }

    return false;
}

static void set_focused(bool focused) {
    if (focused != x11.focused || x11.status == CFX_KEYS_STARTING) {
        cfx_log("hotkeys: the X11 window %s the focus", focused ? "has" : "does not have");
    }

    x11.focused = focused;
    x11.status = CFX_KEYS_READING;
}

static bool asked_for_focus(void) {
    return x11.asked == ASKED_FOCUS || x11.asked == ASKED_FOCUS_PARENT || x11.asked == ASKED_FOCUS_POINTER;
}

/* ---- events -------------------------------------------------------------------------------- */

static void key_event(cfx_keyboard* keyboard, const uint8_t* event, void (*pressed)(const cfx_hotkey*)) {
    uint16_t type = u16(event, 8);
    uint32_t keycode = u32(event, 16);

    if ((type != XI_RAW_KEY_PRESS && type != XI_RAW_KEY_RELEASE) || !x11.listening || keycode < CFX_XKB_OFFSET
        || keycode - CFX_XKB_OFFSET >= CFX_KEY_COUNT || (u32(event, 24) & XI_KEY_REPEAT) != 0) {
        return;
    }

    uint32_t key = keycode - CFX_XKB_OFFSET;
    uint32_t modifiers = cfx_keyboard_modifiers(keyboard);

    x11.moved[key] = 1;

    /* A press that came after the focus moved, and before it is known where to, is somebody else's. */
    if (!cfx_keyboard_key(keyboard, key, type == XI_RAW_KEY_PRESS) || x11.focus_stale || asked_for_focus()) {
        return;
    }

    if (cfx_keyboard_needs_group(keyboard, key)) {
        x11.waiting = true;
        x11.waiting_key = key;
        x11.waiting_modifiers = modifiers;
        return;
    }

    const cfx_hotkey* hotkey = cfx_keyboard_match(keyboard, key, modifiers);

    if (hotkey != NULL) {
        pressed(hotkey);
    }
}

static void handle_event(cfx_keyboard* keyboard, const uint8_t* event, void (*pressed)(const cfx_hotkey*)) {
    /* The high bit: another program sent it, not the server. Zero: an error, of a window that went
     * away before a request about it arrived. */
    switch (event[0]) {
        case EVENT_FOCUS_IN:
        case EVENT_FOCUS_OUT:
            x11.focus_stale = true;
            break;

        case EVENT_REPARENT:
        case EVENT_DESTROY:
            /* The window that moved is in some chain; every chain with it is followed again. */
            for (uint32_t index = 0; index < x11.window_count; index++) {
                for (uint32_t depth = 0; depth < x11.windows[index].depth; depth++) {
                    if (x11.windows[index].chain[depth] == u32(event, 8)) {
                        x11.windows[index].depth = 1;
                        x11.windows[index].complete = false;
                        break;
                    }
                }
            }

            break;

        case EVENT_MAPPING:
            x11.mapping_stale = x11.mapping_stale || event[4] != 2; /* 2: the buttons of a mouse */
            break;

        case EVENT_GENERIC:
            if (event[1] == x11.xinput) {
                key_event(keyboard, event, pressed);
            }

            break;

        default:
            break;
    }
}

/* ---- answers ------------------------------------------------------------------------------- */

static void take_mapping(cfx_keyboard* keyboard, const uint8_t* reply) {
    uint32_t columns = reply[1];
    uint32_t count = u32(reply, 4);

    cfx_keyboard_begin_map(keyboard);

    for (uint32_t index = 0; columns > 0 && index < x11.keycodes && (index + 1) * columns <= count; index++) {
        uint32_t keysyms[4] = {0}; /* two levels of the first layout, two of the second */

        for (uint32_t column = 0; column < columns && column < 4; column++) {
            keysyms[column] = u32(reply, 32 + (size_t)(index * columns + column) * 4);
        }

        /* A key that is the same on every layout is there once. */
        if (keysyms[2] == 0 && keysyms[3] == 0) {
            keysyms[2] = keysyms[0];
            keysyms[3] = keysyms[1];
        }

        /* Wraps around for the keycodes below the first input code, which are no keys. */
        uint32_t key = (uint32_t)x11.first_keycode + index - CFX_XKB_OFFSET;

        for (uint32_t place = 0; place < 4; place++) {
            cfx_keyboard_set_keysym(keyboard, key, place / 2, place % 2, keysyms[place]);
        }
    }

    /* A third and fourth layout are not in this table in a way one could tell; their keys count by
     * position. */
    cfx_keyboard_end_map(keyboard, columns > 0 ? CFX_KEY_GROUPS : 0);
}

static void drop_window(uint32_t index) {
    x11.windows[index] = x11.windows[--x11.window_count];
    x11.focus_stale = true;
}

static void follow_parent(const uint8_t* reply) {
    /* The window may have gone, or its chain may have been started over, since the question. */
    if (x11.subject >= x11.window_count || x11.windows[x11.subject].complete) {
        return;
    }

    x11_window* window = &x11.windows[x11.subject];

    if (reply == NULL) {
        if (window->depth > 1) {
            window->depth = 1; /* a parent went away; from the window again */
        } else {
            drop_window(x11.subject);
        }

        return;
    }

    uint32_t parent = u32(reply, 12);

    x11.root = u32(reply, 8);

    if (parent == x11.root || parent == WINDOW_NONE || window->depth == MAX_DEPTH) {
        window->complete = true;
        x11.focus_stale = true;
    } else {
        window->chain[window->depth++] = parent;
    }
}

static void take_answer(cfx_keyboard* keyboard, const uint8_t* reply, void (*pressed)(const cfx_hotkey*)) {
    question answered = x11.asked;

    x11.asked = ASKED_NOTHING;

    switch (answered) {
        case ASKED_EXTENSION:
            if (reply == NULL || reply[8] == 0) {
                fail("the server has no XInput extension");
            } else {
                x11.xinput = reply[9];
            }

            break;

        case ASKED_VERSION:
            if (reply == NULL || u16(reply, 8) < 2) {
                fail("the server has no XInput 2");
            } else {
                x11.xinput_ready = true;
            }

            break;

        case ASKED_MAPPING:
            if (reply != NULL) {
                take_mapping(keyboard, reply);
            }

            break;

        case ASKED_PARENT:
            follow_parent(reply);
            break;

        case ASKED_FOCUS: {
            uint32_t focus = reply != NULL ? u32(reply, 8) : WINDOW_NONE;

            if (focus == WINDOW_POINTER_ROOT || (focus == x11.root && x11.root != WINDOW_NONE)) {
                ask_window(ASKED_FOCUS_POINTER, X_QUERY_POINTER, x11.root, true);
            } else if (focus == WINDOW_NONE || is_ours(focus)) {
                set_focused(focus != WINDOW_NONE);
            } else {
                ask_window(ASKED_FOCUS_PARENT, X_QUERY_TREE, focus, true);
            }

            break;
        }

        case ASKED_FOCUS_PARENT: {
            /* Some programs focus a small window beside the one they draw in, in the same frame. */
            uint32_t parent = reply != NULL ? u32(reply, 12) : WINDOW_NONE;

            if (parent == WINDOW_NONE || parent == x11.root || is_ours(parent)) {
                set_focused(is_ours(parent));
            } else {
                ask_window(ASKED_FOCUS_PARENT, X_QUERY_TREE, parent, true);
            }

            break;
        }

        case ASKED_FOCUS_POINTER:
            set_focused(reply != NULL && is_ours(u32(reply, 12)));
            break;

        case ASKED_GROUP:
            if (reply != NULL) {
                cfx_keyboard_set_group(keyboard, (u16(reply, 24) >> 13) & 3u);
            }

            if (x11.waiting) {
                const cfx_hotkey* hotkey = cfx_keyboard_match(keyboard, x11.waiting_key, x11.waiting_modifiers);

                x11.waiting = false;

                if (hotkey != NULL) {
                    pressed(hotkey);
                }
            }

            break;

        case ASKED_HELD:
            for (uint32_t key = 0; reply != NULL && x11.listening && key < CFX_KEY_COUNT; key++) {
                uint32_t keycode = key + CFX_XKB_OFFSET;

                if ((reply[8 + keycode / 8] >> (keycode % 8) & 1) != 0 && !x11.moved[key]) {
                    cfx_keyboard_hold(keyboard, key);
                }
            }

            break;

        case ASKED_PID_ATOM:
            if (reply == NULL || u32(reply, 8) == 0) {
                fail("the X server has no _NET_WM_PID");
            } else {
                x11.pid_atom = u32(reply, 8);
            }

            break;

        case ASKED_XRES:
            x11.xres_known = true;
            x11.xres = reply != NULL && reply[8] != 0 ? reply[9] : 0;
            break;

        case ASKED_OWNER: {
            /* The process that made the window, as the server knows it. In a PID namespace of its own
             * (Steam's container) that is another number than the program's; then _NET_WM_PID decides. */
            bool found = false;

            for (size_t at = 32, end = reply != NULL ? 32 + (size_t)u32(reply, 4) * 4 : 0, ids = 0;
                 reply != NULL && at + 12 <= end && ids < u32(reply, 8); ids++) {
                uint32_t length = u32(reply, at + 8);

                if (u32(reply, at + 4) == XRES_LOCAL_CLIENT_PID && length == 4 && at + 16 <= end
                    && (int32_t)u32(reply, at + 12) == x11.pid) {
                    found = true;
                }

                at += 12 + (size_t)length;
            }

            if (found) {
                cfx_log("hotkeys: X11 window 0x%x is of this process", x11.tops[x11.subject]);
                cfx_x11_add_window(x11.tops[x11.subject]);
            } else {
                x11.next_top = x11.subject; /* the same window again, by its property */
                x11.owner_asked = true;
            }

            break;
        }

        case ASKED_TOPS:
            x11.tops_known = true;
            x11.top_count = 0;

            for (uint32_t index = 0; reply != NULL && index < u16(reply, 16) && index < 256; index++) {
                x11.tops[x11.top_count++] = u32(reply, 32 + (size_t)index * 4);
            }

            break;

        case ASKED_PID:
            /* A window that went away meanwhile, or has no such property, is somebody else's. */
            if (reply != NULL && reply[1] == 32 && u32(reply, 16) >= 1 && (int32_t)u32(reply, 32) == x11.pid) {
                cfx_log("hotkeys: X11 window 0x%x is of this process", x11.tops[x11.subject]);
                cfx_x11_add_window(x11.tops[x11.subject]);
            }

            break;

        case ASKED_NOTHING:
            break;
    }
}

/* The next question of the search for the windows of a process; false when it is done. */
static bool ask_for_windows(void) {
    if (x11.pid == 0) {
        return false;
    }

    if (x11.pid_atom == 0) {
        struct {
            uint8_t opcode, only_if_exists;
            uint16_t length, name_length, pad;
            char name[12];
        } request = {.opcode = X_INTERN_ATOM, .name_length = 11, .name = "_NET_WM_PID"};

        ask(ASKED_PID_ATOM, &request, sizeof(request));
        return true;
    }

    if (!x11.xres_known) {
        struct {
            uint8_t opcode, pad;
            uint16_t length, name_length, pad2;
            char name[12];
        } request = {.opcode = X_QUERY_EXTENSION, .name_length = 10, .name = "X-Resource"};

        ask(ASKED_XRES, &request, sizeof(request));
        return true;
    }

    if (!x11.tops_known) {
        ask_window(ASKED_TOPS, X_QUERY_TREE, x11.root, true);
        return true;
    }

    if (x11.next_top < x11.top_count && x11.xres != 0 && !x11.owner_asked) {
        struct {
            uint8_t opcode, minor;
            uint16_t length;
            uint32_t specs, client, mask;
        } request = {.opcode = x11.xres,
                     .minor = XRES_QUERY_CLIENT_IDS,
                     .specs = 1,
                     .client = x11.tops[x11.next_top],
                     .mask = XRES_LOCAL_CLIENT_PID};

        x11.subject = x11.next_top++;
        ask(ASKED_OWNER, &request, sizeof(request));
        return true;
    }

    if (x11.next_top < x11.top_count) {
        struct {
            uint8_t opcode, delete;
            uint16_t length;
            uint32_t window, property, type, offset, longs;
        } request = {.opcode = X_GET_PROPERTY,
                     .window = x11.tops[x11.next_top],
                     .property = x11.pid_atom,
                     .type = ATOM_CARDINAL,
                     .longs = 1};

        x11.subject = x11.next_top++;
        x11.owner_asked = false;
        ask(ASKED_PID, &request, sizeof(request));
        return true;
    }

    if (x11.window_count == 0) {
        fail("no X11 window of this process");
    }

    x11.pid = 0; /* done */
    return false;
}

/* ---- questions ----------------------------------------------------------------------------- */

static void ask_next(cfx_keyboard* keyboard) {
    if (x11.xinput == 0) {
        struct {
            uint8_t opcode, pad;
            uint16_t length, name_length, pad2;
            char name[16];
        } request = {.opcode = X_QUERY_EXTENSION, .name_length = 15, .name = "XInputExtension"};

        ask(ASKED_EXTENSION, &request, sizeof(request));
        return;
    }

    if (!x11.xinput_ready) {
        struct {
            uint8_t opcode, minor;
            uint16_t length, major_version, minor_version;
        } request = {.opcode = x11.xinput, .minor = XI_QUERY_VERSION, .major_version = 2, .minor_version = 2};

        ask(ASKED_VERSION, &request, sizeof(request));
        return;
    }

    if (x11.mapping_stale) {
        struct {
            uint8_t opcode, pad;
            uint16_t length;
            uint8_t first, count;
            uint16_t pad2;
        } request = {.opcode = X_GET_KEYBOARD_MAPPING, .first = x11.first_keycode, .count = x11.keycodes};

        x11.mapping_stale = false;
        ask(ASKED_MAPPING, &request, sizeof(request));
        return;
    }

    if (ask_for_windows()) {
        return;
    }

    for (uint32_t index = 0; index < x11.window_count; index++) {
        x11_window* window = &x11.windows[index];

        if (!window->complete) {
            /* Observed first, so that a parent it gets right after the answer is not missed. */
            observe(window->chain[window->depth - 1]);
            x11.subject = index;
            ask_window(ASKED_PARENT, X_QUERY_TREE, window->chain[window->depth - 1], true);
            return;
        }
    }

    if (x11.waiting) {
        ask_window(ASKED_GROUP, X_QUERY_POINTER, x11.root, true);
        return;
    }

    if (x11.focus_stale) {
        x11.focus_stale = false;
        ask_window(ASKED_FOCUS, X_GET_INPUT_FOCUS, 0, false);
        return;
    }

    if (x11.focused != x11.listening) {
        listen(x11.focused);
        cfx_keyboard_release_all(keyboard);
        x11.held_stale = x11.focused;
        x11.waiting = false;
    }

    if (x11.held_stale) {
        x11.held_stale = false;
        memset(x11.moved, 0, sizeof(x11.moved));
        ask_window(ASKED_HELD, X_QUERY_KEYMAP, 0, false);
    }
}

/* ---- the reader ---------------------------------------------------------------------------- */

bool cfx_x11_start(const char* display) {
    memset(&x11, 0, sizeof(x11));

    if (!load()) {
        fail("there is no libxcb.so.1");
        return false;
    }

    void* connection = xcb.connect(display, NULL);

    if (connection == NULL || xcb.connection_has_error(connection) != 0) {
        fail("no connection to the X server");

        if (connection != NULL) {
            xcb.disconnect(connection);
        }

        return false;
    }

    /* A program that closed its standard streams would print into this connection. */
    if (xcb.get_file_descriptor(connection) < 3) {
        fail("the program has no standard streams");
        xcb.disconnect(connection);
        return false;
    }

    const uint8_t* setup = xcb.get_setup(connection);

    /* The root of the first screen, behind the vendor's name and the pixmap formats. */
    size_t screens = 40 + ((size_t)u16(setup, 24) + 3) / 4 * 4 + (size_t)setup[29] * 8;

    x11.connection = connection;
    x11.root = u32(setup, screens);
    x11.first_keycode = setup[34];
    x11.keycodes = (uint8_t)(setup[35] - setup[34] + 1);
    x11.mapping_stale = true;
    return true;
}

void cfx_x11_stop(bool own) {
    if (x11.connection != NULL) {
        if (own) {
            xcb.disconnect(x11.connection);
        } else {
            /* xcb_disconnect shuts the socket down, which the parent still uses. */
            close(xcb.get_file_descriptor(x11.connection));
        }
    }

    memset(&x11, 0, sizeof(x11));
}

void cfx_x11_find_windows_of(int32_t pid) {
    if (x11.connection != NULL) {
        x11.pid = pid;
    }
}

void cfx_x11_add_window(uint32_t window) {
    if (x11.connection == NULL) {
        return;
    }

    for (uint32_t index = 0; index < x11.window_count; index++) {
        if (x11.windows[index].chain[0] == window) {
            return;
        }
    }

    if (x11.window_count < MAX_WINDOWS) {
        x11.windows[x11.window_count++] = (x11_window){.chain = {window}, .depth = 1};
    }
}

void cfx_x11_remove_window(uint32_t window) {
    for (uint32_t index = 0; index < x11.window_count; index++) {
        if (x11.windows[index].chain[0] == window) {
            /* An answer under way belongs to a window by its place, and the places change. */
            if (x11.asked == ASKED_PARENT) {
                x11.subject = MAX_WINDOWS;
            }

            drop_window(index);
            return;
        }
    }
}

bool cfx_x11_step(cfx_keyboard* keyboard, void (*pressed)(const cfx_hotkey* hotkey)) {
    if (x11.connection == NULL || x11.status == CFX_KEYS_FAILED) {
        return false;
    }

    for (void* event; (event = xcb.poll_for_event(x11.connection)) != NULL; free(event)) {
        handle_event(keyboard, event, pressed);
    }

    if (x11.asked != ASKED_NOTHING) {
        void* reply = NULL;
        void* error = NULL;

        if (xcb.poll_for_reply(x11.connection, x11.sequence, &reply, &error) != 0) {
            take_answer(keyboard, reply, pressed);
            free(reply);
            free(error);
        }
    }

    if (xcb.connection_has_error(x11.connection) != 0) {
        fail("the X server closed the connection");
        return false;
    }

    if (x11.asked == ASKED_NOTHING && x11.status != CFX_KEYS_FAILED) {
        ask_next(keyboard);
    }

    xcb.flush(x11.connection);
    return x11.asked != ASKED_NOTHING;
}

cfx_keys_status cfx_x11_status(void) {
    return x11.status;
}
