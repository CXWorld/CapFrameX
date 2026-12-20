#define _GNU_SOURCE
#include "link.h"
#include "keys.h"

#include <errno.h>
#include <fcntl.h>
#include <pwd.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/types.h>
#include <sys/un.h>
#include <time.h>
#include <unistd.h>

#define CONNECT_INTERVAL_NS 1000000000ull /* a missing daemon is asked for once per second */
#define POLL_INTERVAL_NS 50000000ull      /* what the daemon said is read every 50 ms */
#define FLUSH_INTERVAL_NS 10000000ull     /* a buffered frame leaves after 10 ms at the latest */

/* One frame message as it goes onto the socket: the three parts follow each other without a gap. */
typedef struct {
    cfx_message_header header;
    cfx_frames_header frames;
    cfx_frame frame[CFX_MAX_FRAMES_PER_MESSAGE];
} frame_message;

_Static_assert(sizeof(frame_message) == sizeof(cfx_message_header) + sizeof(cfx_frames_header)
                                            + CFX_MAX_FRAMES_PER_MESSAGE * sizeof(cfx_frame),
               "a frame message has no padding");

static struct {
    int fd;                    /* -1: not connected */
    pid_t owner;               /* the process that connected; a forked child must not use fd */
    bool streaming;
    bool rejected;             /* the daemon speaks another protocol: stay away for good */
    uint64_t next_connect_ns;
    uint64_t next_poll_ns;
    uint64_t oldest_frame_ns;  /* when the first buffered frame was added */
    uint32_t buffered;
    uint32_t dropped;
    cfx_layer_hello hello;
    frame_message message;
} link_state = {.fd = -1};

static int debug_enabled = -1;

/* A path instead of 1 sends the lines to that file: a game started by Steam has no stderr to read. */
static const char* debug_file;

bool cfx_log_enabled(void) {
    if (debug_enabled < 0) {
        const char* value = getenv("CAPFRAMEX_LAYER_DEBUG");
        debug_enabled = value != NULL && value[0] != '\0' && value[0] != '0';
        debug_file = debug_enabled && value[0] == '/' ? value : NULL;
    }

    return debug_enabled != 0;
}

void cfx_log(const char* format, ...) {
    if (!cfx_log_enabled()) {
        return;
    }

    char line[512];
    va_list arguments;
    va_start(arguments, format);
    vsnprintf(line, sizeof(line), format, arguments);
    va_end(arguments);

    FILE* output = debug_file != NULL ? fopen(debug_file, "a") : NULL;

    fprintf(output != NULL ? output : stderr, "[capframex-layer %d] %s\n", (int)getpid(), line);

    if (output != NULL) {
        fclose(output);
    }
}

static void copy_text(char* target, size_t size, const char* source) {
    memset(target, 0, size);

    if (source != NULL) {
        strncpy(target, source, size - 1);
    }
}

void cfx_link_set_application(const char* application_name, uint32_t application_version,
                              const char* engine_name, uint32_t engine_version, uint32_t api_version) {
    copy_text(link_state.hello.application_name, sizeof(link_state.hello.application_name), application_name);
    copy_text(link_state.hello.engine_name, sizeof(link_state.hello.engine_name), engine_name);
    link_state.hello.application_version = application_version;
    link_state.hello.engine_version = engine_version;
    link_state.hello.api_version = api_version;
}

bool cfx_link_streaming(void) {
    return link_state.streaming;
}

/* Closes the connection and forgets what was buffered for it. */
static void disconnect(const char* reason) {
    if (link_state.fd >= 0) {
        cfx_log("disconnected from the daemon: %s", reason);
        close(link_state.fd);
    }

    link_state.fd = -1;
    link_state.streaming = false;
    link_state.buffered = 0;
    link_state.dropped = 0;
    cfx_keys_set_hotkeys(&(cfx_hotkeys){.count = 0}); /* nobody left to tell of a press */
}

typedef enum { SENT, WOULD_BLOCK, BROKEN } send_result;

/* Hands one datagram to the kernel without ever waiting: all of it is queued, or none of it. */
static send_result send_datagram(const void* data, size_t size) {
    ssize_t sent = send(link_state.fd, data, size, MSG_DONTWAIT | MSG_NOSIGNAL);

    if (sent == (ssize_t)size) {
        return SENT;
    }

    if (sent < 0 && (errno == EAGAIN || errno == EWOULDBLOCK || errno == ENOBUFS || errno == EINTR)) {
        return WOULD_BLOCK;
    }

    return BROKEN;
}

static uint64_t now_ns(void) {
    struct timespec time;
    clock_gettime(CLOCK_MONOTONIC, &time);
    return (uint64_t)time.tv_sec * 1000000000ull + (uint64_t)time.tv_nsec;
}

/* Sends a message that must not get lost. A daemon that does not take it is given up on; the next
 * connect tells it everything again. */
static bool send_control(uint32_t type, const void* payload, uint32_t size) {
    struct {
        cfx_message_header header;
        uint8_t payload[sizeof(cfx_layer_swapchain)];
    } message;

    if (link_state.fd < 0 || size > sizeof(message.payload)) {
        return false;
    }

    message.header.type = type;
    message.header.payload_size = size;
    message.header.timestamp_ns = now_ns();
    memcpy(message.payload, payload, size);

    if (send_datagram(&message, sizeof(message.header) + size) == SENT) {
        return true;
    }

    disconnect("the daemon did not take a message");
    return false;
}

void cfx_link_send_swapchain(const cfx_layer_swapchain* swapchain) {
    send_control(CFX_MSG_LAYER_SWAPCHAIN, swapchain, sizeof(*swapchain));
}

void cfx_link_send_hotkey_press(const cfx_hotkey_press* press) {
    send_control(CFX_MSG_LAYER_HOTKEY_PRESSED, press, sizeof(*press));
}

void cfx_link_send_hotkey_state(const cfx_hotkey_state* state) {
    send_control(CFX_MSG_LAYER_HOTKEY_STATE, state, sizeof(*state));
}

void cfx_link_flush(uint64_t now) {
    if (link_state.buffered == 0 || link_state.fd < 0) {
        link_state.buffered = 0;
        return;
    }

    uint32_t count = link_state.buffered;
    frame_message* message = &link_state.message;

    message->header.type = CFX_MSG_LAYER_FRAMES;
    message->header.payload_size = (uint32_t)(sizeof(cfx_frames_header) + count * sizeof(cfx_frame));
    message->header.timestamp_ns = now;
    message->frames.count = count;
    message->frames.dropped = link_state.dropped;
    link_state.buffered = 0;

    switch (send_datagram(message, sizeof(cfx_message_header) + message->header.payload_size)) {
        case SENT:
            link_state.dropped = 0;
            break;

        case WOULD_BLOCK:
            /* The daemon does not read. The game goes on; the reader learns how much it missed. */
            if (link_state.dropped <= UINT32_MAX - count) {
                link_state.dropped += count;
            }
            break;

        case BROKEN:
            disconnect("sending frames failed");
            break;
    }
}

void cfx_link_add_frame(const cfx_frame* frame, uint64_t now) {
    if (!link_state.streaming) {
        return;
    }

    if (link_state.buffered == 0) {
        link_state.oldest_frame_ns = now;
    }

    link_state.message.frame[link_state.buffered++] = *frame;

    if (link_state.buffered == CFX_MAX_FRAMES_PER_MESSAGE) {
        cfx_link_flush(now);
    }
}

/* Where the daemon listens. Empty when no path can be built or it does not fit a socket address. */
static void socket_path(char* path, size_t size) {
    const char* directory = getenv(CFX_SOCKET_DIRECTORY_ENV);
    int length;

    if (directory != NULL && directory[0] == '/') {
        length = snprintf(path, size, "%s/%s", directory, CFX_LAYER_SOCKET_NAME);
    } else {
        const char* home = getenv("HOME");

        if (home == NULL || home[0] != '/') {
            struct passwd* user = getpwuid(getuid());
            home = user != NULL ? user->pw_dir : NULL;
        }

        if (home == NULL) {
            path[0] = '\0';
            return;
        }

        length = snprintf(path, size, "%s/%s/%s", home, CFX_SOCKET_DIRECTORY, CFX_LAYER_SOCKET_NAME);
    }

    if (length < 0 || (size_t)length >= size) {
        path[0] = '\0';
    }
}

static void try_connect(void) {
    struct sockaddr_un address = {.sun_family = AF_UNIX};

    socket_path(address.sun_path, sizeof(address.sun_path));

    if (address.sun_path[0] == '\0') {
        link_state.rejected = true;
        cfx_log("no usable path for the daemon's socket; the layer stays silent");
        return;
    }

    /* Non-blocking from the start: a daemon whose backlog is full must not hold the game either. */
    int fd = socket(AF_UNIX, SOCK_SEQPACKET | SOCK_CLOEXEC | SOCK_NONBLOCK, 0);

    if (fd < 0) {
        return;
    }

    /* A game that closed its standard streams would get one of their numbers here, and its next
     * printf would end up in the socket. */
    if (fd < 3) {
        int moved = fcntl(fd, F_DUPFD_CLOEXEC, 3);
        close(fd);

        if (moved < 0) {
            return;
        }

        fd = moved;
    }

    if (connect(fd, (struct sockaddr*)&address, sizeof(address)) != 0) {
        close(fd);
        return;
    }

    link_state.fd = fd;
    link_state.owner = getpid();
    link_state.streaming = false;
    link_state.buffered = 0;
    link_state.dropped = 0;
    link_state.hello.protocol_version = CFX_PROTOCOL_VERSION;
    link_state.hello.layer_version = CFX_LAYER_VERSION;
    link_state.hello.pid = (int32_t)link_state.owner;
    link_state.hello.pointer_bits = (uint32_t)(sizeof(void*) * 8);
    cfx_log("connected to the daemon at %s", address.sun_path);

    if (send_control(CFX_MSG_LAYER_HELLO, &link_state.hello, sizeof(link_state.hello))) {
        cfx_layer_resend_swapchains();
    }
}

/* Reads everything the daemon sent since the last look. */
static void read_daemon(void) {
    for (;;) {
        union {
            cfx_message_header header;
            uint8_t bytes[256];
        } message;

        ssize_t size = recv(link_state.fd, message.bytes, sizeof(message.bytes), MSG_DONTWAIT);

        if (size == 0) {
            disconnect("the daemon closed the connection");
            return;
        }

        if (size < 0) {
            if (errno == EINTR) {
                continue;
            }

            if (errno != EAGAIN && errno != EWOULDBLOCK) {
                disconnect("reading from the daemon failed");
            }

            return;
        }

        if ((size_t)size < sizeof(cfx_message_header)
            || message.header.payload_size != (size_t)size - sizeof(cfx_message_header)) {
            continue;
        }

        const uint8_t* payload = message.bytes + sizeof(cfx_message_header);

        if (message.header.type == CFX_MSG_LAYER_WELCOME && message.header.payload_size >= sizeof(cfx_welcome)) {
            cfx_welcome welcome;
            memcpy(&welcome, payload, sizeof(welcome));

            if (!welcome.accepted) {
                link_state.rejected = true;
                disconnect("the daemon speaks another protocol version");
                return;
            }
        } else if (message.header.type == CFX_MSG_LAYER_STREAM
                   && message.header.payload_size >= sizeof(cfx_layer_stream)) {
            cfx_layer_stream stream;
            memcpy(&stream, payload, sizeof(stream));
            link_state.streaming = stream.enabled != 0;
            cfx_log("frames %s", link_state.streaming ? "requested" : "no longer requested");

            if (!link_state.streaming) {
                link_state.buffered = 0;
            }
        } else if (message.header.type == CFX_MSG_LAYER_HOTKEYS
                   && message.header.payload_size >= sizeof(cfx_hotkeys)) {
            cfx_hotkeys hotkeys;
            memcpy(&hotkeys, payload, sizeof(hotkeys));

            if (hotkeys.count <= CFX_MAX_HOTKEYS) {
                cfx_log("hotkeys: %u wanted", hotkeys.count);
                cfx_keys_set_hotkeys(&hotkeys);
            }
        }
    }
}

void cfx_link_close(void) {
    if (link_state.fd >= 0) {
        close(link_state.fd);
        link_state.fd = -1;
    }

    link_state.streaming = false;
    link_state.buffered = 0;
    link_state.rejected = true;
}

void cfx_link_tick(uint64_t now) {
    if (link_state.fd < 0) {
        if (!link_state.rejected && now >= link_state.next_connect_ns) {
            link_state.next_connect_ns = now + CONNECT_INTERVAL_NS;
            try_connect();
        }

        return;
    }

    if (now >= link_state.next_poll_ns) {
        link_state.next_poll_ns = now + POLL_INTERVAL_NS;

        if (getpid() != link_state.owner) {
            /* A fork: the connection is the parent's, with the parent's identity. */
            close(link_state.fd);
            link_state.fd = -1;
            link_state.streaming = false;
            link_state.buffered = 0;
            link_state.next_connect_ns = 0;
            cfx_keys_forked();
            return;
        }

        read_daemon();

        if (link_state.fd < 0) {
            return;
        }
    }

    if (link_state.buffered > 0 && now - link_state.oldest_frame_ns >= FLUSH_INTERVAL_NS) {
        cfx_link_flush(now);
    }
}
