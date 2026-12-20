/*
 * The X11 key reader (layer/keys_x11.c) against a server that is played here: a tree of windows, the
 * focus, and keys. Its libxcb functions are replaced, so no X server and no libxcb take part.
 */
#include "../layer/keys_x11.c"

#include <stdarg.h>

#include "check.h"

enum { ROOT = 1000, FRAME = 10, GAME = 11, CANVAS = 12, HELPER = 13, OTHER = 20, XI = 131, XRES = 140, F11_KEY = 87, ALT_KEY = 56 };

static struct {
    uint32_t focus;
    uint32_t pointer;         /* the child of the root it is in */
    uint32_t group;
    uint8_t held[32];
    bool listening;
    uint32_t frame_of_game;   /* ROOT before the window manager took the window */
    bool canvas_gone, broken, no_xinput, silent;
    int32_t pid_of_game;   /* _NET_WM_PID of the game's frame, 0: none */
    int32_t maker_of_game; /* the process that made it, as X-Resource says; 0: the server has no X-Resource */
    uint32_t property_asks;
    uint32_t observed[64], observed_count;
    uint32_t sent;            /* requests so far */
    uint8_t* events[64];
    uint32_t first_event, last_event;
    uint8_t* reply;           /* to the request answered */
    unsigned int answered;
    bool disconnected;
} server;

static uint32_t pressed_ids[16];
static uint32_t pressed_count;
static cfx_keyboard keyboard;

void cfx_log(const char* format, ...) {
    (void)format;
}

static void on_press(const cfx_hotkey* hotkey) {
    pressed_ids[pressed_count++ % 16] = hotkey->id;
}

static void put32(uint8_t* bytes, size_t offset, uint32_t value) {
    memcpy(bytes + offset, &value, 4);
}

static void put16(uint8_t* bytes, size_t offset, uint16_t value) {
    memcpy(bytes + offset, &value, 2);
}

static uint8_t* event(uint8_t type) {
    uint8_t* bytes = calloc(1, 64);
    bytes[0] = type;
    server.events[server.last_event++ % 64] = bytes;
    return bytes;
}

static uint32_t parent_of(uint32_t window) {
    switch (window) {
        case CANVAS:
        case HELPER:
            return GAME;
        case GAME:
            return server.frame_of_game;
        default:
            return ROOT;
    }
}

static bool exists(uint32_t window) {
    return window == ROOT || window == FRAME || window == GAME || (window == CANVAS && !server.canvas_gone)
        || window == HELPER || window == OTHER;
}

static void* fake_connect(const char* display, int* screen) {
    (void)display;
    (void)screen;
    return &server;
}

static void fake_disconnect(void* connection) {
    (void)connection;
    server.disconnected = true;
}

static int fake_error(void* connection) {
    (void)connection;
    return server.broken;
}

static const void* fake_setup(void* connection) {
    static uint8_t setup[64];
    (void)connection;
    setup[24] = 3; /* a vendor's name of three bytes, padded to four */
    setup[29] = 1; /* one pixmap format */
    setup[34] = 8;
    setup[35] = 255;
    put32(setup, 40 + 3 + 8, 0xdead); /* where a reader that forgets the padding would look */
    put32(setup, 40 + 4 + 8, ROOT);
    return setup;
}

static unsigned int fake_request(void* connection, int flags, struct iovec* parts, const xcb_request* request) {
    const uint8_t* bytes = parts[0].iov_base;

    (void)connection;
    CHECK(request->opcode == bytes[0]);
    CHECK(parts[0].iov_len % 4 == 0);
    CHECK((flags == 0) == (request->is_void != 0));
    server.sent++;

    if (bytes[0] == X_CHANGE_WINDOW_ATTRIBUTES) {
        server.observed[server.observed_count++ % 64] = u32(bytes, 4);
        return server.sent;
    }

    if (bytes[0] == XI && bytes[1] == XI_SELECT_EVENTS) {
        CHECK(u32(bytes, 4) == ROOT);
        server.listening = u32(bytes, 16) != 0;
        return server.sent;
    }

    CHECK(server.reply == NULL); /* one question at a time */

    uint8_t* reply = calloc(1, 32 + 248 * 16);
    uint32_t window = bytes[0] == X_QUERY_TREE || bytes[0] == X_QUERY_POINTER ? u32(bytes, 4) : ROOT;

    server.answered = server.sent;
    server.reply = reply;
    reply[0] = 1;

    switch (bytes[0]) {
        case X_QUERY_EXTENSION:
            if (memcmp(bytes + 8, "X-Resource", u16(bytes, 4)) == 0) {
                reply[8] = server.maker_of_game != 0;
                reply[9] = XRES;
                break;
            }
            CHECK(memcmp(bytes + 8, "XInputExtension", u16(bytes, 4)) == 0);
            reply[8] = !server.no_xinput;
            reply[9] = XI;
            break;
        case XRES:
            CHECK(bytes[1] == XRES_QUERY_CLIENT_IDS && u32(bytes, 4) == 1 && u32(bytes, 12) == XRES_LOCAL_CLIENT_PID);
            put32(reply, 8, 2); /* two answers: one of another kind first, then the process */
            put32(reply, 32 + 4, 1);
            put32(reply, 32 + 8, 4);
            put32(reply, 32 + 12, 77);
            put32(reply, 48 + 4, XRES_LOCAL_CLIENT_PID);
            put32(reply, 48 + 8, 4);
            put32(reply, 48 + 12, (uint32_t)(u32(bytes, 8) == FRAME ? server.maker_of_game : 1));
            put32(reply, 4, 8);
            break;
        case XI:
            CHECK(bytes[1] == XI_QUERY_VERSION);
            put16(reply, 8, 2);
            break;
        case X_GET_KEYBOARD_MAPPING:
            CHECK(bytes[4] == 8 && bytes[5] == 248);
            reply[1] = 4;
            put32(reply, 4, 248 * 4);
            put32(reply, 32 + F11_KEY * 16, 0xffc8);
            put32(reply, 32 + ALT_KEY * 16, 0xffe9);
            put32(reply, 32 + 44 * 16, 'z');     /* z and y, and the other way round on layout 2 */
            put32(reply, 32 + 44 * 16 + 8, 'y');
            put32(reply, 32 + 21 * 16, 'y');
            put32(reply, 32 + 21 * 16 + 8, 'z');
            break;
        case X_INTERN_ATOM:
            CHECK(memcmp(bytes + 8, "_NET_WM_PID", u16(bytes, 4)) == 0);
            put32(reply, 8, 333);
            break;
        case X_GET_PROPERTY:
            server.property_asks++;
            CHECK(u32(bytes, 8) == 333 && u32(bytes, 12) == ATOM_CARDINAL);
            if (u32(bytes, 4) == FRAME && server.pid_of_game != 0) {
                reply[1] = 32;
                put32(reply, 16, 1);
                put32(reply, 32, (uint32_t)server.pid_of_game);
            } else if (u32(bytes, 4) == OTHER) {
                reply[1] = 32;
                put32(reply, 16, 1);
                put32(reply, 32, 1);
            }
            break;
        case X_QUERY_TREE:
            if (exists(window)) {
                put32(reply, 8, ROOT);
                put32(reply, 12, window == ROOT ? 0 : parent_of(window));
                if (window == ROOT) {
                    put16(reply, 16, 2);
                    put32(reply, 32, OTHER);
                    put32(reply, 36, FRAME);
                }
            } else {
                reply[0] = 0; /* an error */
            }
            break;
        case X_GET_INPUT_FOCUS:
            put32(reply, 8, server.focus);
            break;
        case X_QUERY_POINTER:
            put32(reply, 12, server.pointer);
            put16(reply, 24, (uint16_t)(server.group << 13));
            break;
        case X_QUERY_KEYMAP:
            memcpy(reply + 8, server.held, 32);
            break;
        default:
            CHECK(!"a request nobody expected");
    }

    return server.sent;
}

static int fake_flush(void* connection) {
    (void)connection;
    return 1;
}

static void* fake_event(void* connection) {
    (void)connection;
    return server.first_event < server.last_event ? server.events[server.first_event++ % 64] : NULL;
}

static int fake_reply(void* connection, unsigned int sequence, void** reply, void** error) {
    (void)connection;

    if (server.broken) {
        return 1;
    }

    CHECK(sequence == server.answered);

    if (server.silent || server.reply == NULL) {
        return 0;
    }

    *(server.reply[0] == 0 ? error : reply) = server.reply;
    server.reply = NULL;
    return 1;
}

static int fake_descriptor(void* connection) {
    (void)connection;
    return 42;
}

static void steps(int count) {
    while (count-- > 0) {
        cfx_x11_step(&keyboard, on_press);
    }
}

static void key(uint32_t code, bool down) {
    if (server.listening) {
        uint8_t* bytes = event(EVENT_GENERIC);
        bytes[1] = XI;
        put16(bytes, 8, down ? XI_RAW_KEY_PRESS : XI_RAW_KEY_RELEASE);
        put16(bytes, 10, 3);
        put32(bytes, 16, code + 8);
    }
}

static void focus(uint32_t window) {
    server.focus = window;
    put32(event(EVENT_FOCUS_IN), 4, FRAME);
}

static void start(void) {
    const cfx_hotkeys wanted = {.count = 2, .hotkeys = {{1, 0, 0xffc8, F11_KEY}, {2, CFX_MODIFIER_ALT, 'z', 44}}};

    cfx_x11_stop(true);
    free(server.reply);
    while (server.first_event < server.last_event) {
        free(server.events[server.first_event++ % 64]);
    }

    memset(&server, 0, sizeof(server));
    memset(&keyboard, 0, sizeof(keyboard));
    server.frame_of_game = FRAME;
    server.focus = GAME;
    pressed_count = 0;
    cfx_keyboard_set_hotkeys(&keyboard, &wanted);
    CHECK(cfx_x11_start(NULL));
    cfx_x11_add_window(CANVAS);
}

static bool observed(uint32_t window) {
    for (uint32_t index = 0; index < server.observed_count; index++) {
        if (server.observed[index] == window) {
            return true;
        }
    }

    return false;
}

static void test_it_reads_while_its_window_has_the_focus(void) {
    start();
    CHECK(cfx_x11_status() == CFX_KEYS_STARTING);
    steps(16);
    CHECK(cfx_x11_status() == CFX_KEYS_READING);
    CHECK(observed(CANVAS) && observed(GAME) && observed(FRAME) && !observed(ROOT));
    CHECK(server.listening);

    key(F11_KEY, true);
    steps(1);
    CHECK(pressed_count == 1 && pressed_ids[0] == 1);
    key(F11_KEY, false);
    steps(1);

    /* Another window: it is not only ignored, the server is not asked for keys any more. */
    focus(OTHER);
    key(F11_KEY, true); /* sent before the server knew; the focus had gone */
    key(F11_KEY, false);
    steps(6);
    CHECK(!server.listening);
    CHECK(pressed_count == 1);

    focus(GAME);
    steps(6);
    CHECK(server.listening);
    key(F11_KEY, true);
    steps(1);
    CHECK(pressed_count == 2);

    /* With nothing to do it asks nothing. */
    uint32_t sent = server.sent;
    steps(50);
    CHECK(server.sent == sent);
}

static void test_who_has_the_focus(void) {
    static const struct { uint32_t focus, pointer; bool ours; } cases[] = {
        {CANVAS, 0, true}, {GAME, 0, true}, {FRAME, 0, true},
        {HELPER, 0, true},       /* a window beside the one drawn to, in the same one */
        {OTHER, 0, false}, {WINDOW_NONE, FRAME, false},
        {WINDOW_POINTER_ROOT, FRAME, true}, {WINDOW_POINTER_ROOT, OTHER, false}, {ROOT, FRAME, true},
        {999, 0, false},         /* it is gone already */
    };

    start();
    steps(16);

    for (size_t index = 0; index < sizeof(cases) / sizeof(cases[0]); index++) {
        server.pointer = cases[index].pointer;
        focus(cases[index].focus);
        steps(8);
        CHECK(x11.focused == cases[index].ours);
        CHECK(server.listening == cases[index].ours);
    }
}

static void test_windows_that_move_and_go(void) {
    start();
    server.frame_of_game = ROOT;
    steps(16);
    CHECK(!observed(FRAME));

    /* The window manager puts it into a frame and gives that the focus. */
    server.frame_of_game = FRAME;
    put32(event(EVENT_REPARENT), 8, GAME);
    steps(12);
    CHECK(observed(FRAME));
    focus(FRAME);
    steps(8);
    CHECK(x11.focused);

    server.canvas_gone = true;
    put32(event(EVENT_DESTROY), 8, CANVAS);
    steps(8);
    CHECK(x11.window_count == 0);
    CHECK(!server.listening);

    start();
    steps(16);
    cfx_x11_add_window(OTHER);
    cfx_x11_add_window(OTHER);
    CHECK(x11.window_count == 2);
    steps(2);
    cfx_x11_remove_window(CANVAS);
    steps(12);
    CHECK(x11.window_count == 1);
    CHECK(!x11.focused); /* the focus is still on the window that left */
    focus(OTHER);
    steps(8);
    CHECK(x11.focused);
}

static void test_keys_held_before(void) {
    start();
    server.held[(F11_KEY + 8) / 8] |= (uint8_t)(1u << ((F11_KEY + 8) % 8));
    server.held[(ALT_KEY + 8) / 8] |= (uint8_t)(1u << ((ALT_KEY + 8) % 8));
    steps(16);
    CHECK(keyboard.down[F11_KEY] && keyboard.down[ALT_KEY]);
    key(F11_KEY, true);
    steps(1);
    CHECK(pressed_count == 0);

    /* A key released while the question was under way is not held, whatever the answer says. */
    start();
    server.held[(ALT_KEY + 8) / 8] |= (uint8_t)(1u << ((ALT_KEY + 8) % 8));
    while (x11.asked != ASKED_HELD) {
        steps(1);
    }
    key(ALT_KEY, false);
    steps(2);
    CHECK(!keyboard.down[ALT_KEY]);
}

static void test_the_active_layout_decides(void) {
    start();
    steps(16);
    server.group = 1;
    key(ALT_KEY, true);
    key(44, true);
    key(44, false);
    key(ALT_KEY, false); /* released before the server said which layout it is */
    steps(4);
    CHECK(pressed_count == 0);
    key(ALT_KEY, true);
    key(21, true);
    steps(4);
    CHECK(pressed_count == 1 && pressed_ids[0] == 2);
}

static void test_events_that_are_none_of_its_business(void) {
    start();
    steps(16);
    uint32_t sent = server.sent;

    put32(event(EVENT_FOCUS_IN | 0x80), 4, FRAME); /* from another program, not from the server */
    event(0);                                       /* an error */
    event(EVENT_MAPPING)[4] = 2;                    /* the buttons of a mouse */
    uint8_t* repeat = event(EVENT_GENERIC);
    repeat[1] = XI;
    put16(repeat, 8, XI_RAW_KEY_PRESS);
    put32(repeat, 16, F11_KEY + 8);
    put32(repeat, 24, XI_KEY_REPEAT);
    uint8_t* low = event(EVENT_GENERIC);
    low[1] = XI;
    put16(low, 8, XI_RAW_KEY_PRESS);
    put32(low, 16, 3);
    uint8_t* foreign = event(EVENT_GENERIC);
    foreign[1] = XI + 1;
    put16(foreign, 8, XI_RAW_KEY_PRESS);
    put32(foreign, 16, F11_KEY + 8);
    steps(3);
    CHECK(pressed_count == 0);
    CHECK(server.sent == sent);

    event(EVENT_MAPPING)[4] = 1; /* the keyboard's: its keysyms are asked for again */
    steps(1);
    CHECK(x11.asked == ASKED_MAPPING);
}

static void test_servers_that_do_not_help(void) {
    start();
    server.no_xinput = true;
    steps(4);
    CHECK(cfx_x11_status() == CFX_KEYS_FAILED);
    CHECK(!cfx_x11_step(&keyboard, on_press));

    /* One that answers nothing is asked once and waited for without waiting. */
    start();
    server.silent = true;
    steps(100);
    CHECK(server.sent == 1);
    CHECK(cfx_x11_status() == CFX_KEYS_STARTING);

    start();
    steps(5);
    server.broken = true;
    steps(1);
    CHECK(cfx_x11_status() == CFX_KEYS_FAILED);
    cfx_x11_stop(true);
    CHECK(server.disconnected);
    CHECK(x11.connection == NULL);
}

/* Below gamescope's layer the reader is told no window and looks for those of the process. */
static void test_the_windows_of_a_process(void) {
    start();
    cfx_x11_remove_window(CANVAS);
    server.pid_of_game = 4242;
    cfx_x11_find_windows_of(4242);
    steps(24);
    CHECK(x11.window_count == 1 && x11.windows[0].chain[0] == FRAME);
    CHECK(cfx_x11_status() == CFX_KEYS_READING && x11.focused); /* GAME has the focus, in FRAME */
    key(F11_KEY, true);
    steps(1);
    CHECK(pressed_count == 1);

    /* vkcube sets no _NET_WM_PID; the server knows who made the window. */
    start();
    cfx_x11_remove_window(CANVAS);
    server.maker_of_game = 4242;
    cfx_x11_find_windows_of(4242);
    steps(24);
    CHECK(x11.window_count == 1 && x11.windows[0].chain[0] == FRAME && cfx_x11_status() == CFX_KEYS_READING);
    CHECK(server.property_asks == 1); /* only for the window the server named another process for */

    /* In Steam's container the server's number is another one; Wine's _NET_WM_PID is the program's. */
    start();
    cfx_x11_remove_window(CANVAS);
    server.maker_of_game = 99;
    server.pid_of_game = 4242;
    cfx_x11_find_windows_of(4242);
    steps(24);
    CHECK(x11.window_count == 1 && x11.windows[0].chain[0] == FRAME);
    CHECK(server.property_asks == 2);

    /* A Wayland program in gamescope has no X11 window. */
    start();
    cfx_x11_remove_window(CANVAS);
    cfx_x11_find_windows_of(4242);
    steps(24);
    CHECK(cfx_x11_status() == CFX_KEYS_FAILED && !server.listening);
}

int main(void) {
    xcb.connect = fake_connect;
    xcb.disconnect = fake_disconnect;
    xcb.connection_has_error = fake_error;
    xcb.get_setup = fake_setup;
    xcb.send_request = fake_request;
    xcb.flush = fake_flush;
    xcb.poll_for_event = fake_event;
    xcb.poll_for_reply = fake_reply;
    xcb.get_file_descriptor = fake_descriptor;

    test_it_reads_while_its_window_has_the_focus();
    test_who_has_the_focus();
    test_windows_that_move_and_go();
    test_keys_held_before();
    test_the_active_layout_decides();
    test_events_that_are_none_of_its_business();
    test_servers_that_do_not_help();
    test_the_windows_of_a_process();
    return failures == 0 ? 0 : 1;
}
