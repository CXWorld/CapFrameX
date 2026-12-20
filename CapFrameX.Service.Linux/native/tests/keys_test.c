/*
 * When the hotkeys are read (layer/keys.c): for which surface, from when to when, and that nothing
 * is done before the daemon hands over hotkeys. The two readers are played here.
 */
#include "../layer/keys.c"

#include <stdarg.h>
#include <stdlib.h>
#include <sys/stat.h>

#include "check.h"

static struct {
    int x11_starts, x11_stops, wayland_starts, wayland_stops, forgotten, steps;
    bool refuse;
    uint32_t windows[16], window_count;
    cfx_keys_status status;
    uint32_t press; /* the hotkey the next step reports, by its place, plus one */
    void* wayland_display;
    bool gamescope;
    int32_t looked_for; /* the process whose windows the X11 reader was to find */
} reader;

static struct {
    uint32_t presses, states;
    cfx_hotkey_state state;
    cfx_hotkey_press press;
    bool lose_daemon;
} daemon_side;

void cfx_log(const char* format, ...) {
    (void)format;
}

void cfx_link_send_hotkey_press(const cfx_hotkey_press* press) {
    daemon_side.presses++;
    daemon_side.press = *press;

    if (daemon_side.lose_daemon) { /* what the link does when the daemon does not take it */
        cfx_keys_set_hotkeys(&(cfx_hotkeys){.count = 0});
    }
}

void cfx_link_send_hotkey_state(const cfx_hotkey_state* state) {
    daemon_side.states++;
    daemon_side.state = *state;
}

bool cfx_x11_start(const char* display) {
    (void)display;
    reader.x11_starts++;
    reader.window_count = 0;
    return !reader.refuse;
}

void cfx_x11_stop(bool own) {
    reader.x11_stops++;
    reader.forgotten += !own;
}

void cfx_x11_find_windows_of(int32_t pid) {
    reader.looked_for = pid;
}

bool cfx_wayland_is_gamescope(void* display) {
    (void)display;
    return reader.gamescope;
}

void cfx_x11_add_window(uint32_t window) {
    reader.windows[reader.window_count++] = window;
}

void cfx_x11_remove_window(uint32_t window) {
    CHECK(reader.window_count > 0);
    CHECK(reader.windows[0] == window || reader.windows[1] == window);
    reader.window_count--;
}

static bool step(cfx_keyboard* keyboard, void (*pressed)(const cfx_hotkey*)) {
    reader.steps++;

    if (reader.press > 0) {
        pressed(&keyboard->wanted.hotkeys[reader.press - 1]);
        reader.press = 0;
        CHECK(daemon_side.presses == 0 || !daemon_side.lose_daemon); /* sent after the step, not in it */
    }

    return false;
}

bool cfx_x11_step(cfx_keyboard* keyboard, void (*pressed)(const cfx_hotkey*)) {
    return step(keyboard, pressed);
}

cfx_keys_status cfx_x11_status(void) {
    return reader.status;
}

bool cfx_wayland_start(void* display) {
    reader.wayland_starts++;
    reader.wayland_display = display;
    return !reader.refuse;
}

void cfx_wayland_stop(bool display_lives) {
    reader.wayland_stops++;
    reader.forgotten += !display_lives;
}

void cfx_wayland_step(cfx_keyboard* keyboard, void (*pressed)(const cfx_hotkey*)) {
    step(keyboard, pressed);
}

cfx_keys_status cfx_wayland_status(void) {
    return reader.status;
}

static const cfx_hotkeys two = {.count = 2, .hotkeys = {{0, 0, 0xffc8, 87}, {0, CFX_MODIFIER_ALT, 'r', 19}}};
static const cfx_hotkeys none = {.count = 0};
static int wayland_display;
static VkInstance instance = (VkInstance)(uintptr_t)1;
static uint64_t clock_ns;

static VkSurfaceKHR surface(uintptr_t number) {
    VkSurfaceKHR handle;
    uint64_t value = number;
    memcpy(&handle, &value, sizeof(handle));
    return handle;
}

static void ticks(int count) {
    while (count-- > 0 && cfx_keys_wanted()) {
        cfx_keys_tick(clock_ns += 5000000);
    }
}

static void reset(void) {
    cfx_keys_close();
    memset(&reader, 0, sizeof(reader));
    memset(&daemon_side, 0, sizeof(daemon_side));
    reader.status = CFX_KEYS_READING;
}

static void test_nothing_happens_before_hotkeys_are_wanted(void) {
    reset();
    cfx_keys_x11_surface(instance, surface(1), NULL, 77);
    cfx_keys_surface_used(surface(1));
    CHECK(!cfx_keys_wanted());
    ticks(10);
    cfx_keys_surface_destroyed(surface(1));
    cfx_keys_wayland_surface(instance, surface(2), &reader);
    cfx_keys_surface_used(surface(2));
    cfx_keys_instance_destroyed(instance);
    CHECK(reader.x11_starts + reader.wayland_starts + reader.x11_stops + reader.wayland_stops + reader.steps == 0);
    CHECK(daemon_side.states == 0);
}

static void test_it_reads_from_the_hotkeys_to_their_end(void) {
    reset();
    cfx_keys_x11_surface(instance, surface(1), NULL, 77);
    cfx_keys_x11_surface(instance, surface(2), NULL, 78); /* never presented to */
    cfx_keys_set_hotkeys(&two);
    ticks(3);
    CHECK(reader.x11_starts == 0); /* no window is shown yet */
    cfx_keys_surface_used(surface(1));
    cfx_keys_surface_used(surface(1));
    reader.status = CFX_KEYS_STARTING;
    ticks(3);
    CHECK(reader.x11_starts == 1 && reader.window_count == 1 && reader.windows[0] == 77);
    CHECK(daemon_side.states == 0);
    reader.status = CFX_KEYS_READING;
    ticks(5);
    CHECK(daemon_side.states == 1 && daemon_side.state.state == CFX_HOTKEYS_READ);
    CHECK(daemon_side.state.window_system == CFX_WINDOW_SYSTEM_X11);

    reader.press = 2;
    ticks(1);
    CHECK(daemon_side.presses == 1 && daemon_side.press.hotkey.keysym == 'r' && daemon_side.press.pressed_ns == clock_ns);

    cfx_keys_surface_used(surface(2));
    CHECK(reader.window_count == 2);
    cfx_keys_surface_destroyed(surface(1));
    CHECK(reader.window_count == 1 && reader.x11_stops == 0);

    cfx_keys_set_hotkeys(&none);
    CHECK(reader.x11_stops == 1 && !cfx_keys_wanted());

    /* Wanted again: read again, and said again. */
    cfx_keys_set_hotkeys(&two);
    ticks(3);
    CHECK(reader.x11_starts == 2 && daemon_side.states == 2);

    cfx_keys_surface_destroyed(surface(2));
    CHECK(reader.x11_stops == 2);
    CHECK(daemon_side.state.state == CFX_HOTKEYS_UNREAD);
    ticks(5);
    CHECK(reader.x11_starts == 2);
}

static void test_it_looks_no_more_than_250_times_a_second(void) {
    reset();
    cfx_keys_x11_surface(instance, surface(1), NULL, 77);
    cfx_keys_surface_used(surface(1));
    cfx_keys_set_hotkeys(&two);
    ticks(2);
    reader.steps = 0;

    for (int frame = 0; frame < 5000; frame++) { /* a second at 5000 frames */
        cfx_keys_tick(clock_ns += 200000);
    }

    CHECK(reader.steps >= 245 && reader.steps <= 251);
}

static void test_the_daemon_may_go_while_a_press_is_sent(void) {
    reset();
    cfx_keys_x11_surface(instance, surface(1), NULL, 77);
    cfx_keys_surface_used(surface(1));
    cfx_keys_set_hotkeys(&two);
    ticks(2);
    daemon_side.lose_daemon = true;
    reader.press = 1;
    cfx_keys_tick(clock_ns += 5000000);
    CHECK(daemon_side.presses == 1);
    CHECK(reader.x11_stops == 1 && !cfx_keys_wanted());
}

static void test_a_window_whose_keys_cannot_be_read(void) {
    reset();
    reader.refuse = true;
    cfx_keys_x11_surface(instance, surface(1), NULL, 77);
    cfx_keys_surface_used(surface(1));
    cfx_keys_set_hotkeys(&two);
    ticks(20);
    CHECK(reader.x11_starts == 1); /* once, not with every frame */
    CHECK(daemon_side.states == 1 && daemon_side.state.state == CFX_HOTKEYS_FAILED);
    CHECK(daemon_side.state.window_system == CFX_WINDOW_SYSTEM_X11);

    /* Another window is another try. */
    reader.refuse = false;
    cfx_keys_wayland_surface(instance, surface(2), &wayland_display);
    cfx_keys_surface_used(surface(2));
    ticks(3);
    CHECK(reader.wayland_starts == 1 && reader.wayland_display == &wayland_display);
    CHECK(daemon_side.state.state == CFX_HOTKEYS_READ && daemon_side.state.window_system == CFX_WINDOW_SYSTEM_WAYLAND);

    /* One that stops working says so and is not tried again. */
    reader.status = CFX_KEYS_FAILED;
    ticks(10);
    CHECK(reader.wayland_starts == 1 && reader.wayland_stops == 1);
    CHECK(daemon_side.state.state == CFX_HOTKEYS_FAILED);
}

/* Straight to a display, without a window, or through a surface another layer made. */
static void test_a_surface_that_is_no_window(void) {
    reset();
    cfx_keys_surface_used(surface(9));
    cfx_keys_set_hotkeys(&two);
    ticks(5);
    CHECK(reader.x11_starts + reader.wayland_starts == 0);
    CHECK(daemon_side.states == 1 && daemon_side.state.state == CFX_HOTKEYS_FAILED);
    CHECK(daemon_side.state.window_system == CFX_WINDOW_SYSTEM_OTHER);

    cfx_keys_x11_surface(instance, surface(1), NULL, 77);
    cfx_keys_surface_used(surface(1));
    ticks(3);
    CHECK(daemon_side.states == 2 && daemon_side.state.state == CFX_HOTKEYS_READ);

    /* The program goes over to a Wayland window: still read, and said which it is. */
    cfx_keys_wayland_surface(instance, surface(2), &wayland_display);
    cfx_keys_surface_used(surface(2));
    ticks(3);
    CHECK(reader.x11_stops == 1 && reader.wayland_starts == 1);
    CHECK(daemon_side.states == 3 && daemon_side.state.window_system == CFX_WINDOW_SYSTEM_WAYLAND);
}

/* gamescope's layer above this one turned the game's X11 surface into a Wayland one. */
static void test_below_gamescope(void) {
    reset();
    reader.gamescope = true;
    setenv("DISPLAY", ":1", 1);
    cfx_keys_wayland_surface(instance, surface(1), &wayland_display);
    cfx_keys_surface_used(surface(1));
    cfx_keys_set_hotkeys(&two);
    ticks(3);
    CHECK(reader.x11_starts == 1 && reader.wayland_starts == 0 && reader.looked_for == getpid());
    CHECK(daemon_side.state.state == CFX_HOTKEYS_READ && daemon_side.state.window_system == CFX_WINDOW_SYSTEM_X11);

    /* No X11 window of the process: a Wayland program in gamescope, which gets its keys there. */
    reader.status = CFX_KEYS_FAILED;
    ticks(1);
    reader.status = CFX_KEYS_READING;
    ticks(3);
    CHECK(reader.x11_starts == 1 && reader.wayland_starts == 1);
    CHECK(daemon_side.state.window_system == CFX_WINDOW_SYSTEM_WAYLAND);

    /* Without an X server, or outside gamescope, the Wayland window it is. */
    reset();
    unsetenv("DISPLAY");
    reader.gamescope = true;
    cfx_keys_wayland_surface(instance, surface(1), &wayland_display);
    cfx_keys_surface_used(surface(1));
    cfx_keys_set_hotkeys(&two);
    ticks(3);
    CHECK(reader.x11_starts == 0 && reader.wayland_starts == 1);
}

static void test_what_belongs_to_the_program_is_left_alone_when_it_may_be_gone(void) {
    /* The surface is destroyed: its display is still there. */
    reset();
    cfx_keys_wayland_surface(instance, surface(1), &reader);
    cfx_keys_surface_used(surface(1));
    cfx_keys_set_hotkeys(&two);
    ticks(2);
    cfx_keys_surface_destroyed(surface(1));
    CHECK(reader.wayland_stops == 1 && reader.forgotten == 0);

    /* It was left to the instance, or to the end of the process: the display may be closed. */
    cfx_keys_wayland_surface(instance, surface(1), &reader);
    cfx_keys_surface_used(surface(1));
    ticks(2);
    cfx_keys_instance_destroyed(instance);
    CHECK(reader.wayland_stops == 2 && reader.forgotten == 1);

    cfx_keys_wayland_surface(instance, surface(1), &reader);
    cfx_keys_surface_used(surface(1));
    ticks(2);
    cfx_keys_close();
    CHECK(reader.wayland_stops == 3 && reader.forgotten == 2);

    /* A forked child only forgets its parent's connection. */
    reset();
    cfx_keys_x11_surface(instance, surface(1), NULL, 77);
    cfx_keys_surface_used(surface(1));
    cfx_keys_set_hotkeys(&two);
    ticks(2);
    cfx_keys_forked();
    CHECK(reader.x11_stops == 1 && reader.forgotten == 1 && !cfx_keys_wanted());
    cfx_keys_set_hotkeys(&two);
    ticks(2);
    keys.owner++; /* the child ends, and with it its copy of the layer */
    cfx_keys_close();
    CHECK(reader.x11_stops == 2 && reader.forgotten == 2);
}

static void test_more_surfaces_than_it_remembers(void) {
    reset();

    for (uintptr_t number = 1; number <= MAX_SURFACES + 4; number++) {
        cfx_keys_x11_surface(instance, surface(number), NULL, (uint32_t)number);
    }

    cfx_keys_surface_used(surface(MAX_SURFACES + 4));
    cfx_keys_set_hotkeys(&two);
    ticks(3);
    CHECK(reader.x11_starts == 0 && daemon_side.state.state == CFX_HOTKEYS_FAILED);
    cfx_keys_instance_destroyed(instance);
    CHECK(keys.surface_count == 0);
}

int main(void) {
    test_nothing_happens_before_hotkeys_are_wanted();
    test_it_reads_from_the_hotkeys_to_their_end();
    test_it_looks_no_more_than_250_times_a_second();
    test_the_daemon_may_go_while_a_press_is_sent();
    test_a_window_whose_keys_cannot_be_read();
    test_a_surface_that_is_no_window();
    test_below_gamescope();
    test_what_belongs_to_the_program_is_left_alone_when_it_may_be_gone();
    test_more_surfaces_than_it_remembers();
    return failures == 0 ? 0 : 1;
}
