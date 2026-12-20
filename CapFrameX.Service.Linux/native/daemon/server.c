/*
 * The CapFrameX daemon's server: one thread, one epoll loop, two sockets.
 *
 * Layers (inside the games) connect to the datagram socket and send their frames; clients (the
 * CapFrameX service) connect to the stream socket, are told which processes have the layer and get
 * the frames of those they subscribe to. The daemon stands between them for two reasons:
 *
 *   - it reads a layer's socket at once, whatever its clients do, so no client can hold up a game;
 *   - it tells a layer to send frames only while a client wants them, so a game nobody looks at
 *     pays nothing.
 *
 * A client may also name hotkeys. The layers of the processes it subscribed to are told them and say
 * when one is pressed while their program has the focus; that goes back to the clients that named it.
 *
 * The same sockets serve the overlay (capframex_overlay_protocol.h). The first message of a
 * connection says which of the two it is about; an overlay layer is a second connection of a
 * process, beside the one of the capture layer. One client publishes the overlay, the newest one.
 * What it publishes lives in overlay.c.
 *
 * Nothing here blocks. What a client does not read is kept for it up to CLIENT_OUTPUT_LIMIT; a
 * client beyond that is disconnected and has to come back. Only this user's processes may connect
 * (socket mode 0600, checked again against the kernel's peer credentials), and what they send is
 * taken as untrusted: every length is checked, and a peer that breaks the protocol is dropped.
 */
#define _GNU_SOURCE
#include "server.h"

#include <errno.h>
#include <fcntl.h>
#include <signal.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <sys/epoll.h>
#include <sys/file.h>
#include <sys/signalfd.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/uio.h>
#include <sys/un.h>
#include <time.h>
#include <unistd.h>

#include "capframex_overlay_protocol.h"
#include "capframex_protocol.h"
#include "log.h"
#include "overlay.h"
#include "process_info.h"

#define MAX_LAYERS 1024 /* connections: a process may have a capture layer and an overlay layer */
#define MAX_CLIENTS 32
#define MAX_SWAPCHAINS 64
#define MAX_SUBSCRIPTIONS 1024
#define CLIENT_OUTPUT_LIMIT (8u * 1024u * 1024u)
#define LAYER_READS_PER_EVENT 64
#define LOCK_FILE_NAME "capframex-daemon.lock"
#define FIRST_LAYER_WITH_HOTKEYS 3u /* CFX_LAYER_VERSION; an older one would skip the message */
#define HOTKEY_FLAGS \
    (CFX_PROCESS_HOTKEYS_READ | CFX_PROCESS_HOTKEYS_FAILED | CFX_PROCESS_X11 | CFX_PROCESS_WAYLAND)

typedef enum {
    SOURCE_LAYER_LISTENER,
    SOURCE_CLIENT_LISTENER,
    SOURCE_SIGNALS,
    SOURCE_LAYER,
    SOURCE_CLIENT,
} source_kind;

/* What an epoll event points at. Peers start with one, so the event leads to the peer. */
typedef struct {
    source_kind kind;
    int fd;
    bool closed; /* closed peers are freed at the end of the loop pass, never in the middle */
} source;

typedef struct layer_peer {
    source source;
    struct layer_peer* next;
    bool greeted;
    bool streaming; /* what the layer was told last */
    cfx_hotkeys hotkeys; /* the same of the hotkeys */
    bool replaced;  /* its process connected again; nobody is told that it is gone */
    cfx_process_info info;
    cfx_layer_swapchain* swapchains;
    uint32_t swapchain_count;
    uint32_t swapchain_capacity;
    uint64_t frames;
    bool overlay;   /* an overlay layer: never greeted as a capture layer, and has a slot */
    uint32_t overlay_slot;
    cfx_overlay_process overlay_info;
} layer_peer;

typedef struct client_peer {
    source source;
    struct client_peer* next;
    bool greeted;
    bool writing; /* EPOLLOUT is armed */
    bool overlay; /* publishes the overlay; never greeted as a capture client */
    uint8_t* input;
    size_t input_capacity; /* a header and the largest payload this client may send */
    size_t input_size;
    uint8_t* output; /* bytes output_sent..output_size wait for the socket */
    size_t output_size;
    size_t output_sent;
    size_t output_capacity;
    int32_t* subscriptions;
    size_t subscription_count;
    size_t subscription_capacity;
    cfx_hotkeys hotkeys;
} client_peer;

static struct {
    int epoll;
    int lock_fd;
    source layer_listener;
    source client_listener;
    source signals;
    layer_peer* layers;
    client_peer* clients;
    client_peer* publisher; /* of the overlay; NULL without one */
    size_t layer_count;
    size_t client_count;
    bool stopping;
    bool reap;
    char layer_path[sizeof(((struct sockaddr_un*)0)->sun_path)];
    char client_path[sizeof(((struct sockaddr_un*)0)->sun_path)];
} server;

bool cfx_debug_logging;

static uint64_t now_ns(void) {
    struct timespec time;
    clock_gettime(CLOCK_MONOTONIC, &time);
    return (uint64_t)time.tv_sec * 1000000000ull + (uint64_t)time.tv_nsec;
}

static void watch(source* watched, uint32_t events) {
    struct epoll_event event = {.events = events, .data.ptr = watched};
    epoll_ctl(server.epoll, EPOLL_CTL_ADD, watched->fd, &event);
}

static void close_source(source* closing) {
    if (closing->closed) {
        return;
    }

    epoll_ctl(server.epoll, EPOLL_CTL_DEL, closing->fd, NULL);
    close(closing->fd);
    closing->closed = true;
    server.reap = true;
}

static void client_send(client_peer* client, uint32_t type, const void* first, size_t first_size,
                        const void* second, size_t second_size);

/* ---- clients: output ---------------------------------------------------------------------- */

static void client_close(client_peer* client, const char* reason) {
    if (client->source.closed) {
        return;
    }

    LOG_INFO("client %d disconnected: %s", client->source.fd, reason);
    close_source(&client->source);

    if (server.publisher == client) {
        server.publisher = NULL;
        cfx_overlay_reset();
    }
}

static void client_arm_output(client_peer* client, bool writing) {
    if (client->writing == writing || client->source.closed) {
        return;
    }

    struct epoll_event event = {.events = EPOLLIN | (writing ? EPOLLOUT : 0), .data.ptr = &client->source};
    epoll_ctl(server.epoll, EPOLL_CTL_MOD, client->source.fd, &event);
    client->writing = writing;
}

/* Keeps bytes for a client whose socket is full. False when it already owes more than the limit. */
static bool client_queue(client_peer* client, const uint8_t* data, size_t size) {
    size_t waiting = client->output_size - client->output_sent;

    if (waiting + size > CLIENT_OUTPUT_LIMIT) {
        return false;
    }

    if (client->output_size + size > client->output_capacity) {
        /* First reuse what was sent already, then grow. */
        if (client->output_sent > 0) {
            memmove(client->output, client->output + client->output_sent, waiting);
            client->output_size = waiting;
            client->output_sent = 0;
        }

        if (waiting + size > client->output_capacity) {
            size_t capacity = client->output_capacity > 0 ? client->output_capacity : 65536;

            while (capacity < waiting + size) {
                capacity *= 2;
            }

            uint8_t* grown = realloc(client->output, capacity);

            if (grown == NULL) {
                return false;
            }

            client->output = grown;
            client->output_capacity = capacity;
        }
    }

    memcpy(client->output + client->output_size, data, size);
    client->output_size += size;
    return true;
}

static void client_send(client_peer* client, uint32_t type, const void* first, size_t first_size,
                        const void* second, size_t second_size) {
    if (client->source.closed) {
        return;
    }

    cfx_message_header header = {
        .type = type,
        .payload_size = (uint32_t)(first_size + second_size),
        .timestamp_ns = now_ns(),
    };
    struct iovec parts[3] = {
        {.iov_base = &header, .iov_len = sizeof(header)},
        {.iov_base = (void*)first, .iov_len = first_size},
        {.iov_base = (void*)second, .iov_len = second_size},
    };
    size_t written = 0;

    /* Nothing waits: straight to the socket. Otherwise behind what waits, to keep the order. */
    if (client->output_size == client->output_sent) {
        struct msghdr message = {.msg_iov = parts, .msg_iovlen = 3};
        ssize_t sent = sendmsg(client->source.fd, &message, MSG_DONTWAIT | MSG_NOSIGNAL);

        if (sent < 0) {
            if (errno != EAGAIN && errno != EWOULDBLOCK && errno != EINTR) {
                client_close(client, "sending to it failed");
                return;
            }

            sent = 0;
        }

        written = (size_t)sent;

        if (written == sizeof(header) + first_size + second_size) {
            return;
        }

        client->output_size = 0;
        client->output_sent = 0;
    }

    for (int index = 0; index < 3; index++) {
        size_t skip = written < parts[index].iov_len ? written : parts[index].iov_len;

        written -= skip;

        if (!client_queue(client, (const uint8_t*)parts[index].iov_base + skip, parts[index].iov_len - skip)) {
            client_close(client, "it does not read what it is sent");
            return;
        }
    }

    client_arm_output(client, true);
}

static void client_writable(client_peer* client) {
    while (client->output_sent < client->output_size) {
        ssize_t sent = send(client->source.fd, client->output + client->output_sent,
                            client->output_size - client->output_sent, MSG_DONTWAIT | MSG_NOSIGNAL);

        if (sent < 0) {
            if (errno == EINTR) {
                continue;
            }

            if (errno == EAGAIN || errno == EWOULDBLOCK) {
                return;
            }

            client_close(client, "sending to it failed");
            return;
        }

        client->output_sent += (size_t)sent;
    }

    client->output_size = 0;
    client->output_sent = 0;
    client_arm_output(client, false);
}

static bool client_subscribed(const client_peer* client, int32_t pid) {
    if (client->source.closed || !client->greeted) {
        return false;
    }

    for (size_t index = 0; index < client->subscription_count; index++) {
        if (client->subscriptions[index] == pid) {
            return true;
        }
    }

    return false;
}

/* ---- layers ------------------------------------------------------------------------------- */

static void broadcast(uint32_t type, const void* payload, size_t size) {
    for (client_peer* client = server.clients; client != NULL; client = client->next) {
        if (client->greeted) {
            client_send(client, type, payload, size, NULL, 0);
        }
    }
}

static void overlay_layer_closed(layer_peer* layer, const char* reason);

static void layer_close(layer_peer* layer, const char* reason) {
    if (layer->source.closed) {
        return;
    }

    if (layer->overlay) {
        close_source(&layer->source);
        overlay_layer_closed(layer, reason);
        return;
    }

    LOG_INFO("layer of pid %d (%s) disconnected after %llu frames: %s", layer->info.pid, layer->info.name,
             (unsigned long long)layer->frames, reason);
    close_source(&layer->source);

    if (layer->greeted && !layer->replaced) {
        cfx_process_ref gone = {.pid = layer->info.pid};
        broadcast(CFX_MSG_PROCESS_GONE, &gone, sizeof(gone));
    }
}

/* With a descriptor to hand over, or -1. */
static bool layer_send_descriptor(layer_peer* layer, uint32_t type, const void* payload, uint32_t size, int descriptor) {
    struct {
        cfx_message_header header;
        uint8_t payload[sizeof(cfx_hotkeys)];
    } message = {.header = {.type = type, .payload_size = size, .timestamp_ns = now_ns()}};

    if (layer->source.closed || size > sizeof(message.payload)) {
        return false;
    }

    memcpy(message.payload, payload, size);

    struct iovec part = {.iov_base = &message, .iov_len = sizeof(message.header) + size};
    struct msghdr datagram = {.msg_iov = &part, .msg_iovlen = 1};
    union {
        struct cmsghdr header; /* for its alignment */
        uint8_t bytes[CMSG_SPACE(sizeof(int))];
    } control = {0};

    if (descriptor >= 0) {
        datagram.msg_control = control.bytes;
        datagram.msg_controllen = sizeof(control.bytes);

        struct cmsghdr* rights = CMSG_FIRSTHDR(&datagram);
        rights->cmsg_level = SOL_SOCKET;
        rights->cmsg_type = SCM_RIGHTS;
        rights->cmsg_len = CMSG_LEN(sizeof(int));
        memcpy(CMSG_DATA(rights), &descriptor, sizeof(descriptor));
    }

    ssize_t sent = sendmsg(layer->source.fd, &datagram, MSG_DONTWAIT | MSG_NOSIGNAL);

    if (sent == (ssize_t)(sizeof(message.header) + size)) {
        return true;
    }

    /* A layer reads every 50 ms while its game presents; one that let its socket fill up is gone
     * or stuck, and it connects again when it is back. */
    layer_close(layer, "it does not take messages");
    return false;
}

static bool layer_send(layer_peer* layer, uint32_t type, const void* payload, uint32_t size) {
    return layer_send_descriptor(layer, type, payload, size, -1);
}

/* Tells a layer whether to send frames, when that changed. */
static void layer_update_stream(layer_peer* layer) {
    if (layer->source.closed || !layer->greeted) {
        return;
    }

    bool wanted = false;

    for (client_peer* client = server.clients; client != NULL && !wanted; client = client->next) {
        wanted = client_subscribed(client, layer->info.pid);
    }

    if (wanted == layer->streaming) {
        return;
    }

    cfx_layer_stream stream = {.enabled = wanted ? 1u : 0u};

    if (layer_send(layer, CFX_MSG_LAYER_STREAM, &stream, sizeof(stream))) {
        layer->streaming = wanted;
        LOG_DEBUG("pid %d: frames %s", layer->info.pid, wanted ? "requested" : "no longer requested");
    }
}

static bool same_hotkey(const cfx_hotkey* one, const cfx_hotkey* other) {
    return one->modifiers == other->modifiers && one->keysym == other->keysym && one->key_code == other->key_code;
}

/* Tells a layer which hotkeys to report, when that changed: those of every client that subscribed to
 * its process. Two clients may want the same one; the layer is told it once. */
static void layer_update_hotkeys(layer_peer* layer) {
    if (layer->source.closed || !layer->greeted || layer->info.layer_version < FIRST_LAYER_WITH_HOTKEYS) {
        return;
    }

    cfx_hotkeys wanted = {0};

    for (client_peer* client = server.clients; client != NULL; client = client->next) {
        if (!client_subscribed(client, layer->info.pid)) {
            continue;
        }

        for (uint32_t index = 0; index < client->hotkeys.count && wanted.count < CFX_MAX_HOTKEYS; index++) {
            cfx_hotkey hotkey = client->hotkeys.hotkeys[index];
            uint32_t known = 0;

            while (known < wanted.count && !same_hotkey(&wanted.hotkeys[known], &hotkey)) {
                known++;
            }

            if (known == wanted.count) {
                hotkey.id = 0;
                wanted.hotkeys[wanted.count++] = hotkey;
            }
        }
    }

    if (memcmp(&wanted, &layer->hotkeys, sizeof(wanted)) != 0
        && layer_send(layer, CFX_MSG_LAYER_HOTKEYS, &wanted, sizeof(wanted))) {
        layer->hotkeys = wanted;
        LOG_DEBUG("pid %d: %u hotkey(s) wanted", layer->info.pid, wanted.count);

        if (wanted.count == 0) {
            layer->info.flags &= ~HOTKEY_FLAGS; /* it says nothing more about them */
        }
    }
}

/* What the clients want of a layer, after that may have changed. */
static void layer_update(layer_peer* layer) {
    layer_update_stream(layer);
    layer_update_hotkeys(layer);
}

static void update_all_layers(void) {
    for (layer_peer* layer = server.layers; layer != NULL; layer = layer->next) {
        layer_update(layer);
    }
}

static void layer_hotkey_pressed(layer_peer* layer, const uint8_t* payload, uint32_t size) {
    cfx_hotkey_press press;

    if (size != sizeof(press)) {
        layer_close(layer, "malformed hotkey message");
        return;
    }

    memcpy(&press, payload, sizeof(press));

    for (client_peer* client = server.clients; client != NULL; client = client->next) {
        for (uint32_t index = 0; index < client->hotkeys.count && client_subscribed(client, layer->info.pid); index++) {
            if (same_hotkey(&client->hotkeys.hotkeys[index], &press.hotkey)) {
                cfx_client_hotkey_press pressed = {
                    .pid = layer->info.pid, .id = client->hotkeys.hotkeys[index].id, .pressed_ns = press.pressed_ns};

                client_send(client, CFX_MSG_HOTKEY_PRESSED, &pressed, sizeof(pressed), NULL, 0);
            }
        }
    }
}

static void layer_hotkey_state(layer_peer* layer, const uint8_t* payload, uint32_t size) {
    cfx_hotkey_state state;

    if (size != sizeof(state)) {
        layer_close(layer, "malformed hotkey message");
        return;
    }

    memcpy(&state, payload, sizeof(state));

    uint32_t flags = state.state == CFX_HOTKEYS_READ ? CFX_PROCESS_HOTKEYS_READ
        : state.state == CFX_HOTKEYS_FAILED ? CFX_PROCESS_HOTKEYS_FAILED : 0;

    if (flags != 0) {
        flags |= state.window_system == CFX_WINDOW_SYSTEM_X11 ? CFX_PROCESS_X11
            : state.window_system == CFX_WINDOW_SYSTEM_WAYLAND ? CFX_PROCESS_WAYLAND : 0;
    }

    /* An answer that crossed the message that nobody wants hotkeys any more. */
    if (layer->hotkeys.count == 0 || (layer->info.flags & HOTKEY_FLAGS) == flags) {
        return;
    }

    layer->info.flags = (layer->info.flags & ~HOTKEY_FLAGS) | flags;
    LOG_DEBUG("pid %d: hotkeys %s", layer->info.pid,
              state.state == CFX_HOTKEYS_READ ? "are read" : state.state == CFX_HOTKEYS_FAILED ? "cannot be read" : "wait");
    broadcast(CFX_MSG_PROCESS, &layer->info, sizeof(layer->info));
}

/* Puts the newest live swap chain into the process description. */
static void layer_describe_swapchains(layer_peer* layer) {
    cfx_process_info* info = &layer->info;
    const cfx_layer_swapchain* newest = NULL;

    for (uint32_t index = 0; index < layer->swapchain_count; index++) {
        if (newest == NULL || layer->swapchains[index].swapchain_id > newest->swapchain_id) {
            newest = &layer->swapchains[index];
        }
    }

    info->swapchain_count = layer->swapchain_count;

    if (newest == NULL) {
        info->width = info->height = info->format = info->color_space = 0;
        info->present_mode = info->min_image_count = 0;
        return;
    }

    info->width = newest->width;
    info->height = newest->height;
    info->format = newest->format;
    info->color_space = newest->color_space;
    info->present_mode = newest->present_mode;
    info->min_image_count = newest->min_image_count;
    info->vendor_id = newest->vendor_id;
    info->device_id = newest->device_id;
    info->driver_version = newest->driver_version;
    memcpy(info->gpu_name, newest->gpu_name, sizeof(info->gpu_name));
}

static void layer_hello(layer_peer* layer, const uint8_t* payload, uint32_t size) {
    cfx_welcome welcome = {.protocol_version = CFX_PROTOCOL_VERSION,
                           .daemon_version = CFX_DAEMON_VERSION,
                           .features = CFX_FEATURE_HOTKEYS};
    cfx_layer_hello hello;
    uint32_t version = 0;

    if (size >= sizeof(version)) {
        memcpy(&version, payload, sizeof(version));
    }

    if (version != CFX_PROTOCOL_VERSION || size != sizeof(hello)) {
        LOG_WARN("layer of pid %d sent a hello of protocol %u and %u bytes, this daemon speaks %u; it is turned away",
                 layer->info.pid, version, size, CFX_PROTOCOL_VERSION);

        if (layer_send(layer, CFX_MSG_LAYER_WELCOME, &welcome, sizeof(welcome))) {
            layer_close(layer, "protocol version");
        }

        return;
    }

    memcpy(&hello, payload, sizeof(hello));
    hello.application_name[sizeof(hello.application_name) - 1] = '\0';
    hello.engine_name[sizeof(hello.engine_name) - 1] = '\0';

    cfx_process_info* info = &layer->info;

    /* The kernel's answer counts; the layer's own is only what is left when the kernel has none
     * (a peer in a PID namespace this daemon cannot see into). */
    if (info->pid <= 0) {
        info->pid = hello.pid;
    }

    info->layer_pid = hello.pid;
    info->layer_version = hello.layer_version;
    info->pointer_bits = hello.pointer_bits;
    info->api_version = hello.api_version;
    info->engine_version = hello.engine_version;
    info->application_version = hello.application_version;
    memcpy(info->application_name, hello.application_name, sizeof(info->application_name));
    memcpy(info->engine_name, hello.engine_name, sizeof(info->engine_name));
    cfx_describe_process(info->pid, info);

    /* A process that connects again before its old connection was noticed as gone. */
    for (layer_peer* other = server.layers; other != NULL; other = other->next) {
        if (other != layer && other->greeted && !other->source.closed && other->info.pid == info->pid) {
            other->replaced = true;
            layer_close(other, "its process connected again");
        }
    }

    welcome.accepted = 1;

    if (!layer_send(layer, CFX_MSG_LAYER_WELCOME, &welcome, sizeof(welcome))) {
        return;
    }

    layer->greeted = true;
    LOG_INFO("layer connected: pid %d, %s (%s)%s%s", info->pid, info->name, info->executable_path,
             info->launcher[0] != '\0' ? ", started by " : "", info->launcher);
    layer_update(layer);
    broadcast(CFX_MSG_PROCESS, info, sizeof(*info));
}

static void layer_swapchain(layer_peer* layer, const uint8_t* payload, uint32_t size) {
    cfx_layer_swapchain swapchain;

    if (size != sizeof(swapchain)) {
        layer_close(layer, "malformed swap chain message");
        return;
    }

    memcpy(&swapchain, payload, sizeof(swapchain));
    swapchain.gpu_name[sizeof(swapchain.gpu_name) - 1] = '\0';

    uint32_t index = 0;

    while (index < layer->swapchain_count && layer->swapchains[index].swapchain_id != swapchain.swapchain_id) {
        index++;
    }

    if (swapchain.state == CFX_SWAPCHAIN_DESTROYED) {
        if (index == layer->swapchain_count) {
            return;
        }

        layer->swapchains[index] = layer->swapchains[--layer->swapchain_count];
    } else if (index < layer->swapchain_count) {
        layer->swapchains[index] = swapchain;
    } else {
        if (layer->swapchain_count == MAX_SWAPCHAINS) {
            return;
        }

        if (layer->swapchain_count == layer->swapchain_capacity) {
            uint32_t capacity = layer->swapchain_capacity > 0 ? layer->swapchain_capacity * 2 : 2;
            cfx_layer_swapchain* grown = realloc(layer->swapchains, capacity * sizeof(*grown));

            if (grown == NULL) {
                return;
            }

            layer->swapchains = grown;
            layer->swapchain_capacity = capacity;
        }

        layer->swapchains[layer->swapchain_count++] = swapchain;
    }

    layer_describe_swapchains(layer);
    LOG_DEBUG("pid %d: %u swap chain(s), newest %ux%u on %s", layer->info.pid, layer->info.swapchain_count,
              layer->info.width, layer->info.height, layer->info.gpu_name);
    broadcast(CFX_MSG_PROCESS, &layer->info, sizeof(layer->info));
}

static void layer_frames(layer_peer* layer, const uint8_t* payload, uint32_t size) {
    cfx_frames_header frames;

    if (size < sizeof(frames)) {
        layer_close(layer, "malformed frame message");
        return;
    }

    memcpy(&frames, payload, sizeof(frames));

    if (frames.count == 0 || frames.count > CFX_MAX_FRAMES_PER_MESSAGE
        || size != sizeof(frames) + (size_t)frames.count * sizeof(cfx_frame)) {
        layer_close(layer, "malformed frame message");
        return;
    }

    layer->frames += frames.count;

    cfx_client_frames_header header = {.pid = layer->info.pid, .count = frames.count, .dropped = frames.dropped};

    for (client_peer* client = server.clients; client != NULL; client = client->next) {
        if (client_subscribed(client, layer->info.pid)) {
            client_send(client, CFX_MSG_FRAMES, &header, sizeof(header), payload + sizeof(frames),
                        (size_t)frames.count * sizeof(cfx_frame));
        }
    }
}

/* ---- overlay layers ----------------------------------------------------------------------- */

static void publish_overlay_process(const layer_peer* layer) {
    if (server.publisher != NULL) {
        client_send(server.publisher, CFX_MSG_OVERLAY_PROCESS, &layer->overlay_info, sizeof(layer->overlay_info), NULL, 0);
    }
}

static void overlay_layer_closed(layer_peer* layer, const char* reason) {
    LOG_INFO("overlay layer of pid %d disconnected: %s", layer->info.pid, reason);
    cfx_overlay_release_slot(layer->overlay_slot);

    if (!layer->replaced && server.publisher != NULL) {
        cfx_overlay_process_ref gone = {.pid = layer->info.pid};
        client_send(server.publisher, CFX_MSG_OVERLAY_PROCESS_GONE, &gone, sizeof(gone), NULL, 0);
    }
}

static void overlay_layer_hello(layer_peer* layer, const uint8_t* payload, uint32_t size) {
    cfx_overlay_layer_welcome welcome = {
        .overlay_version = CFX_OVERLAY_PROTOCOL_VERSION, .daemon_version = CFX_DAEMON_VERSION};
    cfx_overlay_layer_hello hello = {0};

    if (size == sizeof(hello)) {
        memcpy(&hello, payload, sizeof(hello));
    }

    const char* refusal = layer->greeted || layer->overlay ? "it introduced itself twice"
        : hello.overlay_version != CFX_OVERLAY_PROTOCOL_VERSION ? "overlay protocol version"
        : !cfx_overlay_open() ? "no shared memory" : NULL;

    if (refusal == NULL) {
        if (layer->info.pid <= 0) {
            layer->info.pid = hello.pid;
        }

        /* A process that connects again before its old connection was noticed as gone. */
        for (layer_peer* other = server.layers; other != NULL; other = other->next) {
            if (other != layer && other->overlay && !other->source.closed && other->info.pid == layer->info.pid) {
                other->replaced = true;
                layer_close(other, "its process connected again");
            }
        }

        welcome.slot = cfx_overlay_take_slot(layer->info.pid);
        refusal = welcome.slot == CFX_OVERLAY_MAX_LAYERS ? "every slot is taken" : NULL;
    }

    if (refusal != NULL) {
        LOG_WARN("turned away the overlay layer of pid %d: %s", layer->info.pid, refusal);

        if (layer_send(layer, CFX_MSG_OVERLAY_LAYER_WELCOME, &welcome, sizeof(welcome))) {
            layer_close(layer, refusal);
        }

        return;
    }

    layer->overlay = true;
    layer->overlay_slot = welcome.slot;
    layer->overlay_info = (cfx_overlay_process){
        .pid = layer->info.pid,
        .layer_pid = hello.pid,
        .layer_version = hello.layer_version,
        .pointer_bits = hello.pointer_bits,
    };
    welcome.accepted = 1;

    if (layer_send_descriptor(layer, CFX_MSG_OVERLAY_LAYER_WELCOME, &welcome, sizeof(welcome),
                              cfx_overlay_block_descriptor())) {
        LOG_INFO("overlay layer connected: pid %d, slot %u", layer->info.pid, welcome.slot);
        publish_overlay_process(layer);
    }
}

static void overlay_layer_message(layer_peer* layer, uint32_t type, const uint8_t* payload, uint32_t size) {
    if (type == CFX_MSG_OVERLAY_SCENE_REQUEST) {
        int descriptor;
        cfx_overlay_scene_ref current = cfx_overlay_current_scene(&descriptor);

        /* Whatever it asked for, it gets the current one: a scene it missed is of no use. */
        layer_send_descriptor(layer, CFX_MSG_OVERLAY_SCENE, &current, sizeof(current), descriptor);
    } else if (type == CFX_MSG_OVERLAY_REPORT && size == sizeof(cfx_overlay_report)) {
        cfx_overlay_report* report = &layer->overlay_info.report;

        memcpy(report, payload, sizeof(*report));
        report->detail[sizeof(report->detail) - 1] = '\0';
        LOG_DEBUG("overlay of pid %d: state %u, scene %llu, %ux%u %s", layer->info.pid, report->state,
                  (unsigned long long)report->scene_revision, report->width, report->height, report->detail);
        publish_overlay_process(layer);
    }
}

static void layer_readable(layer_peer* layer) {
    /* Aligned for the structures that are copied out of it. */
    static uint64_t storage[CFX_MAX_LAYER_MESSAGE / sizeof(uint64_t)];
    uint8_t* buffer = (uint8_t*)storage;

    for (int reads = 0; reads < LAYER_READS_PER_EVENT && !layer->source.closed; reads++) {
        /* MSG_TRUNC: the real length of the datagram, also when it did not fit. */
        ssize_t size = recv(layer->source.fd, buffer, CFX_MAX_LAYER_MESSAGE, MSG_DONTWAIT | MSG_TRUNC);

        if (size == 0) {
            layer_close(layer, "its process closed the connection");
            return;
        }

        if (size < 0) {
            if (errno == EINTR) {
                continue;
            }

            if (errno != EAGAIN && errno != EWOULDBLOCK) {
                layer_close(layer, strerror(errno));
            }

            return;
        }

        cfx_message_header header;

        if ((size_t)size < sizeof(header) || (size_t)size > CFX_MAX_LAYER_MESSAGE) {
            layer_close(layer, "message of an impossible size");
            return;
        }

        memcpy(&header, buffer, sizeof(header));

        if (header.payload_size != (size_t)size - sizeof(header)) {
            layer_close(layer, "message length does not match its header");
            return;
        }

        const uint8_t* payload = buffer + sizeof(header);

        if (header.type == CFX_MSG_OVERLAY_LAYER_HELLO) {
            overlay_layer_hello(layer, payload, header.payload_size);
        } else if (layer->overlay) {
            overlay_layer_message(layer, header.type, payload, header.payload_size);
        } else if (header.type == CFX_MSG_LAYER_HELLO) {
            layer_hello(layer, payload, header.payload_size);
        } else if (!layer->greeted) {
            layer_close(layer, "it did not introduce itself");
        } else if (header.type == CFX_MSG_LAYER_FRAMES) {
            layer_frames(layer, payload, header.payload_size);
        } else if (header.type == CFX_MSG_LAYER_SWAPCHAIN) {
            layer_swapchain(layer, payload, header.payload_size);
        } else if (header.type == CFX_MSG_LAYER_HOTKEY_PRESSED) {
            layer_hotkey_pressed(layer, payload, header.payload_size);
        } else if (header.type == CFX_MSG_LAYER_HOTKEY_STATE) {
            layer_hotkey_state(layer, payload, header.payload_size);
        }
    }
}

/* ---- clients: input ----------------------------------------------------------------------- */

static void client_subscribe(client_peer* client, int32_t pid, bool subscribe) {
    size_t index = 0;

    while (index < client->subscription_count && client->subscriptions[index] != pid) {
        index++;
    }

    if (subscribe == (index < client->subscription_count)) {
        return;
    }

    if (!subscribe) {
        client->subscriptions[index] = client->subscriptions[--client->subscription_count];
    } else {
        if (client->subscription_count == MAX_SUBSCRIPTIONS) {
            return;
        }

        if (client->subscription_count == client->subscription_capacity) {
            size_t capacity = client->subscription_capacity > 0 ? client->subscription_capacity * 2 : 8;
            int32_t* grown = realloc(client->subscriptions, capacity * sizeof(*grown));

            if (grown == NULL) {
                return;
            }

            client->subscriptions = grown;
            client->subscription_capacity = capacity;
        }

        client->subscriptions[client->subscription_count++] = pid;
    }

    for (layer_peer* layer = server.layers; layer != NULL; layer = layer->next) {
        if (layer->info.pid == pid) {
            layer_update(layer);
        }
    }
}

static void client_set_hotkeys(client_peer* client, const uint8_t* payload, uint32_t size) {
    cfx_hotkeys hotkeys;

    if (size != sizeof(hotkeys)) {
        client_close(client, "malformed hotkey message");
        return;
    }

    memcpy(&hotkeys, payload, sizeof(hotkeys));

    if (hotkeys.count > CFX_MAX_HOTKEYS) {
        client_close(client, "too many hotkeys");
        return;
    }

    client->hotkeys = hotkeys;
    update_all_layers();
}

static void overlay_client_hello(client_peer* client, const cfx_message_header* header, const uint8_t* payload) {
    cfx_overlay_client_welcome welcome = {
        .overlay_version = CFX_OVERLAY_PROTOCOL_VERSION, .daemon_version = CFX_DAEMON_VERSION};
    cfx_overlay_client_hello hello = {0};

    if (header->payload_size == sizeof(hello)) {
        memcpy(&hello, payload, sizeof(hello));
    }

    const size_t capacity = sizeof(cfx_message_header) + CFX_OVERLAY_MAX_REQUEST;
    uint8_t* input = NULL;
    const char* refusal = client->greeted || client->overlay ? "it introduced itself twice"
        : hello.overlay_version != CFX_OVERLAY_PROTOCOL_VERSION ? "overlay protocol version"
        : !cfx_overlay_open() || (input = malloc(capacity)) == NULL ? "no memory" : NULL;

    welcome.accepted = refusal == NULL;
    client_send(client, CFX_MSG_OVERLAY_CLIENT_WELCOME, &welcome, sizeof(welcome), NULL, 0);

    if (refusal != NULL) {
        LOG_WARN("turned away client %d, which wants to publish the overlay: %s", client->source.fd, refusal);
        client_close(client, refusal);
        return;
    }

    /* The caller moves what is left of the input after this message; until then both live. */
    memcpy(input, client->input, client->input_size);
    free(client->input);
    client->input = input;
    client->input_capacity = capacity;
    client->overlay = true;

    if (server.publisher != NULL) {
        client_close(server.publisher, "another client publishes the overlay now");
    }

    server.publisher = client;
    LOG_INFO("client %d publishes the overlay", client->source.fd);

    for (layer_peer* layer = server.layers; layer != NULL; layer = layer->next) {
        if (layer->overlay && !layer->source.closed) {
            publish_overlay_process(layer);
        }
    }
}

static void overlay_client_message(client_peer* client, const cfx_message_header* header, const uint8_t* payload) {
    const char* problem = NULL;

    switch (header->type) {
        case CFX_MSG_OVERLAY_TARGET:
            problem = cfx_overlay_set_target(payload, header->payload_size);
            break;

        case CFX_MSG_OVERLAY_OPTIONS:
            problem = cfx_overlay_set_options(payload, header->payload_size);
            break;

        case CFX_MSG_OVERLAY_VALUES:
            problem = cfx_overlay_set_values(payload, header->payload_size);
            break;

        case CFX_MSG_OVERLAY_SCENE_BEGIN:
            problem = cfx_overlay_scene_begin(payload, header->payload_size);
            break;

        case CFX_MSG_OVERLAY_SCENE_DATA:
            problem = cfx_overlay_scene_data(payload, header->payload_size);
            break;

        case CFX_MSG_OVERLAY_SCENE_END:
            problem = cfx_overlay_scene_end(payload, header->payload_size);
            break;

        default:
            break;
    }

    if (problem != NULL) {
        client_close(client, problem);
    }
}

static void client_message(client_peer* client, const cfx_message_header* header, const uint8_t* payload) {
    if (client->overlay) {
        overlay_client_message(client, header, payload);
        return;
    }

    if (header->type == CFX_MSG_CLIENT_HELLO) {
        cfx_welcome welcome = {.protocol_version = CFX_PROTOCOL_VERSION,
                               .daemon_version = CFX_DAEMON_VERSION,
                               .features = CFX_FEATURE_HOTKEYS};
        cfx_client_hello hello = {0};

        if (header->payload_size >= sizeof(hello)) {
            memcpy(&hello, payload, sizeof(hello));
        }

        welcome.accepted = hello.protocol_version == CFX_PROTOCOL_VERSION;
        client_send(client, CFX_MSG_CLIENT_WELCOME, &welcome, sizeof(welcome), NULL, 0);

        if (!welcome.accepted) {
            LOG_WARN("client %d speaks protocol %u, this daemon %u; it is turned away", client->source.fd,
                     hello.protocol_version, CFX_PROTOCOL_VERSION);
            client_close(client, "protocol version");
            return;
        }

        if (client->greeted) {
            return;
        }

        client->greeted = true;

        for (layer_peer* layer = server.layers; layer != NULL; layer = layer->next) {
            if (layer->greeted && !layer->source.closed) {
                client_send(client, CFX_MSG_PROCESS, &layer->info, sizeof(layer->info), NULL, 0);
            }
        }

        return;
    }

    if (!client->greeted) {
        client_close(client, "it did not introduce itself");
        return;
    }

    if ((header->type == CFX_MSG_CLIENT_SUBSCRIBE || header->type == CFX_MSG_CLIENT_UNSUBSCRIBE)
        && header->payload_size >= sizeof(cfx_process_ref)) {
        cfx_process_ref process;
        memcpy(&process, payload, sizeof(process));
        client_subscribe(client, process.pid, header->type == CFX_MSG_CLIENT_SUBSCRIBE);
    } else if (header->type == CFX_MSG_CLIENT_HOTKEYS) {
        client_set_hotkeys(client, payload, header->payload_size);
    }
}

static void client_readable(client_peer* client) {
    ssize_t size = recv(client->source.fd, client->input + client->input_size,
                        client->input_capacity - client->input_size, MSG_DONTWAIT);

    if (size == 0) {
        client_close(client, "it closed the connection");
        return;
    }

    if (size < 0) {
        if (errno != EAGAIN && errno != EWOULDBLOCK && errno != EINTR) {
            client_close(client, strerror(errno));
        }

        return;
    }

    client->input_size += (size_t)size;

    size_t offset = 0;

    while (!client->source.closed && client->input_size - offset >= sizeof(cfx_message_header)) {
        cfx_message_header header;
        memcpy(&header, client->input + offset, sizeof(header));

        if (header.payload_size > client->input_capacity - sizeof(header)) {
            client_close(client, "message of an impossible size");
            return;
        }

        if (client->input_size - offset < sizeof(header) + header.payload_size) {
            break;
        }

        if (header.type == CFX_MSG_OVERLAY_CLIENT_HELLO) {
            overlay_client_hello(client, &header, client->input + offset + sizeof(header));
        } else {
            client_message(client, &header, client->input + offset + sizeof(header));
        }

        offset += sizeof(header) + header.payload_size;
    }

    memmove(client->input, client->input + offset, client->input_size - offset);
    client->input_size -= offset;
}

/* ---- connections -------------------------------------------------------------------------- */

/* Takes a connection off a listener, and only one of this user. Returns -1 when there is none. */
static int accept_peer(const source* listener, pid_t* pid) {
    int fd = accept4(listener->fd, NULL, NULL, SOCK_NONBLOCK | SOCK_CLOEXEC);

    if (fd < 0) {
        return -1;
    }

    struct ucred peer;
    socklen_t length = sizeof(peer);

    if (getsockopt(fd, SOL_SOCKET, SO_PEERCRED, &peer, &length) != 0 || peer.uid != getuid()) {
        LOG_WARN("turned away a connection that is not this user's");
        close(fd);
        return -1;
    }

    *pid = peer.pid;
    return fd;
}

static void accept_layer(void) {
    pid_t pid;
    int fd = accept_peer(&server.layer_listener, &pid);

    if (fd < 0) {
        return;
    }

    layer_peer* layer = server.layer_count < MAX_LAYERS ? calloc(1, sizeof(*layer)) : NULL;

    if (layer == NULL) {
        LOG_WARN("turned away the layer of pid %d: %d layers are connected already", (int)pid, MAX_LAYERS);
        close(fd);
        return;
    }

    layer->source.kind = SOURCE_LAYER;
    layer->source.fd = fd;
    layer->info.pid = (int32_t)pid;
    layer->next = server.layers;
    server.layers = layer;
    server.layer_count++;
    watch(&layer->source, EPOLLIN);
}

static void accept_client(void) {
    pid_t pid;
    int fd = accept_peer(&server.client_listener, &pid);

    if (fd < 0) {
        return;
    }

    client_peer* client = server.client_count < MAX_CLIENTS ? calloc(1, sizeof(*client)) : NULL;

    if (client != NULL) {
        client->input_capacity = sizeof(cfx_message_header) + CFX_MAX_CLIENT_REQUEST;
        client->input = malloc(client->input_capacity);
    }

    if (client == NULL || client->input == NULL) {
        LOG_WARN("turned away a client: %d clients are connected already", MAX_CLIENTS);
        free(client);
        close(fd);
        return;
    }

    client->source.kind = SOURCE_CLIENT;
    client->source.fd = fd;
    client->next = server.clients;
    server.clients = client;
    server.client_count++;
    watch(&client->source, EPOLLIN);
    LOG_INFO("client %d connected (pid %d)", fd, (int)pid);
}

/* Frees what was closed during this pass, and tells layers whose last reader left to stop. */
static void reap(void) {
    bool client_left = false;

    for (client_peer** link = &server.clients; *link != NULL;) {
        client_peer* client = *link;

        if (!client->source.closed) {
            link = &client->next;
            continue;
        }

        *link = client->next;
        free(client->input);
        free(client->output);
        free(client->subscriptions);
        free(client);
        server.client_count--;
        client_left = true;
    }

    for (layer_peer** link = &server.layers; *link != NULL;) {
        layer_peer* layer = *link;

        if (!layer->source.closed) {
            link = &layer->next;
            continue;
        }

        *link = layer->next;
        free(layer->swapchains);
        free(layer);
        server.layer_count--;
    }

    server.reap = false;

    if (client_left) {
        update_all_layers();
    }
}

static int listen_on(const char* path, int type) {
    struct sockaddr_un address = {.sun_family = AF_UNIX};
    int fd = socket(AF_UNIX, type | SOCK_CLOEXEC | SOCK_NONBLOCK, 0);

    if (fd < 0) {
        LOG_ERROR("cannot create a socket: %s", strerror(errno));
        return -1;
    }

    strncpy(address.sun_path, path, sizeof(address.sun_path) - 1);

    /* The lock says no other daemon serves this directory, so a file here is a leftover. */
    unlink(path);

    mode_t previous = umask(0177);
    int bound = bind(fd, (struct sockaddr*)&address, sizeof(address));
    umask(previous);

    if (bound != 0 || listen(fd, 128) != 0) {
        LOG_ERROR("cannot listen on %s: %s", path, strerror(errno));
        close(fd);
        return -1;
    }

    return fd;
}

/* Creates the directory and every missing one above it. */
static bool make_directory(const char* directory) {
    char path[512];
    size_t length = strlen(directory);

    if (length == 0 || length >= sizeof(path)) {
        return false;
    }

    memcpy(path, directory, length + 1);

    for (char* slash = path + 1; *slash != '\0'; slash++) {
        if (*slash == '/') {
            *slash = '\0';
            mkdir(path, 0700);
            *slash = '/';
        }
    }

    return mkdir(path, 0700) == 0 || errno == EEXIST;
}

int cfx_server_run(const char* socket_directory) {
    char lock_path[512];
    sigset_t signals;

    if (!make_directory(socket_directory)) {
        LOG_ERROR("cannot create %s: %s", socket_directory, strerror(errno));
        return 1;
    }

    if (snprintf(server.layer_path, sizeof(server.layer_path), "%s/%s", socket_directory, CFX_LAYER_SOCKET_NAME)
            >= (int)sizeof(server.layer_path)
        || snprintf(server.client_path, sizeof(server.client_path), "%s/%s", socket_directory,
                    CFX_CLIENT_SOCKET_NAME)
               >= (int)sizeof(server.client_path)
        || snprintf(lock_path, sizeof(lock_path), "%s/%s", socket_directory, LOCK_FILE_NAME) >= (int)sizeof(lock_path)) {
        LOG_ERROR("%s is too long a path for a socket", socket_directory);
        return 1;
    }

    /* One daemon per directory. The lock dies with its process, unlike a socket file. */
    server.lock_fd = open(lock_path, O_RDWR | O_CREAT | O_CLOEXEC, 0600);

    if (server.lock_fd < 0) {
        LOG_ERROR("cannot open %s: %s", lock_path, strerror(errno));
        return 1;
    }

    if (flock(server.lock_fd, LOCK_EX | LOCK_NB) != 0) {
        LOG_INFO("another capframex-daemon already serves %s; nothing to do", socket_directory);
        close(server.lock_fd);
        return 0;
    }

    signal(SIGPIPE, SIG_IGN);
    sigemptyset(&signals);
    sigaddset(&signals, SIGTERM);
    sigaddset(&signals, SIGINT);
    sigprocmask(SIG_BLOCK, &signals, NULL);

    server.epoll = epoll_create1(EPOLL_CLOEXEC);
    server.signals = (source){.kind = SOURCE_SIGNALS, .fd = signalfd(-1, &signals, SFD_CLOEXEC | SFD_NONBLOCK)};
    server.layer_listener =
        (source){.kind = SOURCE_LAYER_LISTENER, .fd = listen_on(server.layer_path, SOCK_SEQPACKET)};
    server.client_listener =
        (source){.kind = SOURCE_CLIENT_LISTENER, .fd = listen_on(server.client_path, SOCK_STREAM)};

    if (server.epoll < 0 || server.signals.fd < 0 || server.layer_listener.fd < 0 || server.client_listener.fd < 0) {
        LOG_ERROR("the daemon could not start");
        unlink(server.layer_path);
        unlink(server.client_path);
        return 1;
    }

    watch(&server.signals, EPOLLIN);
    watch(&server.layer_listener, EPOLLIN);
    watch(&server.client_listener, EPOLLIN);
    LOG_INFO("capframex-daemon %s (protocol %u) listens in %s", CFX_DAEMON_VERSION_TEXT, CFX_PROTOCOL_VERSION,
             socket_directory);

    while (!server.stopping) {
        struct epoll_event events[64];
        int count = epoll_wait(server.epoll, events, 64, -1);

        if (count < 0) {
            if (errno == EINTR) {
                continue;
            }

            LOG_ERROR("waiting for events failed: %s", strerror(errno));
            break;
        }

        for (int index = 0; index < count; index++) {
            source* ready = events[index].data.ptr;

            if (ready->closed) {
                continue;
            }

            switch (ready->kind) {
                case SOURCE_SIGNALS:
                    server.stopping = true;
                    break;

                case SOURCE_LAYER_LISTENER:
                    accept_layer();
                    break;

                case SOURCE_CLIENT_LISTENER:
                    accept_client();
                    break;

                case SOURCE_LAYER:
                    layer_readable((layer_peer*)ready);
                    break;

                case SOURCE_CLIENT:
                    if (events[index].events & (EPOLLIN | EPOLLHUP | EPOLLERR)) {
                        client_readable((client_peer*)ready);
                    }

                    if ((events[index].events & EPOLLOUT) && !ready->closed) {
                        client_writable((client_peer*)ready);
                    }

                    break;
            }
        }

        if (server.reap) {
            reap();
        }
    }

    LOG_INFO("capframex-daemon stops");

    /* The socket files go first, so that nobody connects to a daemon that is leaving. */
    unlink(server.layer_path);
    unlink(server.client_path);
    close(server.layer_listener.fd);
    close(server.client_listener.fd);

    for (layer_peer* layer = server.layers; layer != NULL; layer = layer->next) {
        if (!layer->source.closed) {
            close(layer->source.fd);
            layer->source.closed = true;
        }
    }

    for (client_peer* client = server.clients; client != NULL; client = client->next) {
        if (!client->source.closed) {
            close(client->source.fd);
            client->source.closed = true;
        }
    }

    reap();
    cfx_overlay_close();
    close(server.signals.fd);
    close(server.epoll);
    close(server.lock_fd);
    return 0;
}
