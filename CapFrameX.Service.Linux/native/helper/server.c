/*
 * The telemetry helper's server: one thread, one epoll loop.
 *
 * systemd hands over the listening socket and starts the helper on the first connection; the
 * helper leaves idle_exit_ms after its last client has gone, and systemd starts it again on the
 * next one. A client says hello and is sent the catalogue, subscribes to some of its values at an
 * interval and is sent their averages once per interval, from a timer of its connection that
 * fires on a grid of CLOCK_MONOTONIC. Counters are opened when a subscription names them and
 * closed when it no longer does, so a helper nobody subscribed to counts nothing.
 *
 * Nothing here blocks on a client: a VALUES message the socket cannot take now is dropped. A
 * client of another user than the one the helper serves is disconnected before it can say
 * anything, as is any client that breaks the protocol.
 */
#define _GNU_SOURCE
#include "server.h"

#include <errno.h>
#include <fcntl.h>
#include <signal.h>
#include <stdbool.h>
#include <stdlib.h>
#include <string.h>
#include <sys/epoll.h>
#include <sys/signalfd.h>
#include <sys/socket.h>
#include <sys/timerfd.h>
#include <time.h>
#include <unistd.h>

#include "capframex_helper_protocol.h"
#include "log.h"
#include "values.h"

bool cfx_debug_logging;

enum { TAG_LISTEN = 1, TAG_SIGNALS, TAG_IDLE, TAG_CONNECTION, TAG_TIMER };

typedef struct {
    uint32_t id;
    int handles[2];
    int error; /* -errno of the open; 0 while the counters are open */
    bool has_previous;
    uint64_t previous[2];
} subscribed_value;

typedef struct {
    bool used;
    int fd;
    int timer;
    bool greeted;
    uint32_t interval_ms; /* 0: no subscription */
    uint32_t sequence;
    uint64_t previous_ns; /* when the previous sample was taken; 0 before the first */
    subscribed_value* values;
    uint32_t count;
} connection;

static struct {
    const cfx_server_config* config;
    int epoll;
    int signals;
    int idle;
    connection connections[CFX_HELPER_MAX_CONNECTIONS];
    uint32_t connection_count;
    bool stopping;
    uint8_t message[CFX_HELPER_MAX_MESSAGE + 1];
} server;

static uint64_t now_ns(void) {
    struct timespec time;
    clock_gettime(CLOCK_MONOTONIC, &time);
    return (uint64_t)time.tv_sec * 1000000000ull + (uint64_t)time.tv_nsec;
}

static uint64_t tag(uint32_t kind, uint32_t slot) {
    return ((uint64_t)kind << 32) | slot;
}

static void watch(int fd, uint64_t data) {
    struct epoll_event event = {.events = EPOLLIN, .data.u64 = data};
    epoll_ctl(server.epoll, EPOLL_CTL_ADD, fd, &event);
}

static void arm_idle(bool armed) {
    struct itimerspec spec;
    memset(&spec, 0, sizeof(spec));

    if (armed) {
        spec.it_value.tv_sec = server.config->idle_exit_ms / 1000;
        spec.it_value.tv_nsec = (long)(server.config->idle_exit_ms % 1000) * 1000000L;

        if (spec.it_value.tv_sec == 0 && spec.it_value.tv_nsec == 0) {
            spec.it_value.tv_nsec = 1;
        }
    }

    timerfd_settime(server.idle, 0, &spec, NULL);
}

/* ---- counters and registers -------------------------------------------------------------- */

static bool is_register(const cfx_value* value) {
    return value->method == CFX_METHOD_REGISTER_FIELD || value->method == CFX_METHOD_REGISTER_BIT
           || value->method == CFX_METHOD_BUS_CLOCK;
}

static uint32_t handles_of(const cfx_value* value) {
    switch (value->method) {
        case CFX_METHOD_RATIO:
            return 2;
        case CFX_METHOD_KERNEL_FILE:
            return 0;
        default:
            return 1;
    }
}

static void close_value(subscribed_value* item) {
    const cfx_value* value = &server.config->catalog->values[item->id];

    for (uint32_t c = 0; c < 2; c++) {
        if (item->handles[c] >= 0) {
            if (is_register(value)) {
                server.config->registers->close(server.config->registers, item->handles[c]);
            } else {
                server.config->counters->close(server.config->counters, item->handles[c]);
            }

            LOG_DEBUG("counter close %s %s %s", value->info.device, value->info.name, c == 0 ? "" : "(total)");
            item->handles[c] = -1;
        }
    }
}

static void open_value(subscribed_value* item, uint32_t id) {
    const cfx_value* value = &server.config->catalog->values[id];

    memset(item, 0, sizeof(*item));
    item->id = id;
    item->handles[0] = item->handles[1] = -1;

    for (uint32_t c = 0; c < handles_of(value); c++) {
        const cfx_counter_spec* spec = &value->counters[c];
        int handle = is_register(value)
                         ? server.config->registers->open(server.config->registers, value->register_cpu)
                         : server.config->counters->open(server.config->counters, spec->pmu_type, spec->config, spec->cpu);

        if (handle < 0) {
            LOG_WARN("cannot open the %s of %s%s%s: %s", is_register(value) ? "registers" : "counter",
                     value->info.device, value->info.device[0] ? " " : "", value->info.name, strerror(-handle));
            close_value(item);
            item->error = handle;
            return;
        }

        item->handles[c] = handle;
        LOG_DEBUG("counter open %s %s %s", value->info.device, value->info.name, c == 0 ? "" : "(total)");
    }
}

/* Reads a value's counters; false when one cannot be read. */
static bool read_counters(subscribed_value* item, uint64_t* current) {
    const cfx_value* value = &server.config->catalog->values[item->id];

    for (uint32_t c = 0; c < handles_of(value); c++) {
        if (server.config->counters->read(server.config->counters, item->handles[c], &current[c]) != 0) {
            return false;
        }
    }

    return true;
}

/*
 * The registers read in one sample, so a register that several values decode - the VID of the
 * package's first core, read for "CPU Core" and for that core - is read once.
 */
typedef struct {
    int cpu;
    uint32_t msr;
    int result;
    uint64_t value;
} register_read;

static register_read register_reads[64];
static size_t register_read_count;

static int read_register(const subscribed_value* item, uint64_t* value) {
    const cfx_value* entry = &server.config->catalog->values[item->id];

    for (size_t i = 0; i < register_read_count; i++) {
        if (register_reads[i].cpu == entry->register_cpu && register_reads[i].msr == entry->msr) {
            *value = register_reads[i].value;
            return register_reads[i].result;
        }
    }

    int result = server.config->registers->read(server.config->registers, item->handles[0], entry->msr, value);

    if (register_read_count < sizeof(register_reads) / sizeof(register_reads[0])) {
        register_reads[register_read_count++] =
            (register_read){.cpu = entry->register_cpu, .msr = entry->msr, .result = result, .value = *value};
    }

    return result;
}

static uint64_t bits(uint64_t value, uint32_t low, uint32_t high) {
    uint32_t width = high - low + 1;
    return (value >> low) & (width >= 64 ? UINT64_MAX : ((1ull << width) - 1));
}

/*
 * A value that is a register, decoded, or the kernel's file: what it is at the moment of the
 * sample. The bus clock needs the time stamp counter of the previous sample beside it.
 */
static uint32_t sample_register(subscribed_value* item, uint64_t interval_ns, int64_t* number) {
    const cfx_value* value = &server.config->catalog->values[item->id];
    uint64_t raw = 0;

    switch (value->method) {
        case CFX_METHOD_REGISTER_FIELD: {
            if (read_register(item, &raw) != 0) {
                return CFX_HELPER_VALUE_UNAVAILABLE;
            }

            uint64_t field = bits(raw, value->low_bit, value->high_bit);

            /* 0 is no VID: a processor that does not report it (Windows reads it so too). */
            if (field == 0) {
                return CFX_HELPER_VALUE_UNAVAILABLE;
            }

            *number = cfx_round_value((double)field * value->scale + value->offset, value->info.kind);

            /* The codes at the end of SVI2 stand for "off", which no core that answers is. */
            return *number > 0 ? CFX_HELPER_VALUE_OK : CFX_HELPER_VALUE_UNAVAILABLE;
        }

        case CFX_METHOD_REGISTER_BIT:
            if (read_register(item, &raw) != 0) {
                return CFX_HELPER_VALUE_UNAVAILABLE;
            }

            *number = (int64_t)bits(raw, value->low_bit, value->low_bit);
            return CFX_HELPER_VALUE_OK;

        case CFX_METHOD_KERNEL_FILE: {
            char text[64];
            char* end;

            if (!cfx_read_text(server.config->root, value->path, text, sizeof(text))) {
                return CFX_HELPER_VALUE_UNAVAILABLE;
            }

            long long read = strtoll(text, &end, 10);

            if (end == text || *end != '\0') {
                return CFX_HELPER_VALUE_UNAVAILABLE;
            }

            *number = cfx_round_value((double)read * value->scale, value->info.kind);
            return CFX_HELPER_VALUE_OK;
        }

        case CFX_METHOD_BUS_CLOCK: {
            uint64_t counter = server.config->registers->timestamp_counter(server.config->registers);
            bool had = item->has_previous;
            uint64_t before = item->previous[0];

            item->previous[0] = counter;
            item->has_previous = true;

            if (read_register(item, &raw) != 0 || bits(raw, value->low_bit, value->high_bit) == 0) {
                item->has_previous = false;
                return CFX_HELPER_VALUE_UNAVAILABLE;
            }

            if (!had || interval_ns == 0) {
                return CFX_HELPER_VALUE_PENDING;
            }

            /* The counter's ticks per second over the ratio it runs at: the base clock. */
            double hertz = (double)(counter - before) / ((double)interval_ns / 1e9);
            *number = cfx_round_value(hertz / (double)bits(raw, value->low_bit, value->high_bit) / 1e6, value->info.kind);
            return CFX_HELPER_VALUE_OK;
        }

        default:
            return CFX_HELPER_VALUE_UNAVAILABLE;
    }
}

/* ---- connections ------------------------------------------------------------------------- */

static void end_subscription(connection* client) {
    for (uint32_t i = 0; i < client->count; i++) {
        close_value(&client->values[i]);
    }

    free(client->values);
    client->values = NULL;
    client->count = 0;
    client->interval_ms = 0;
    client->sequence = 0;
    client->previous_ns = 0;

    struct itimerspec off;
    memset(&off, 0, sizeof(off));
    timerfd_settime(client->timer, 0, &off, NULL);
}

static void close_connection(connection* client, const char* reason) {
    if (!client->used) {
        return;
    }

    LOG_INFO("client %d disconnected: %s", client->fd, reason);
    end_subscription(client);
    epoll_ctl(server.epoll, EPOLL_CTL_DEL, client->fd, NULL);
    epoll_ctl(server.epoll, EPOLL_CTL_DEL, client->timer, NULL);
    close(client->fd);
    close(client->timer);
    client->used = false;

    if (--server.connection_count == 0) {
        arm_idle(true);
    }
}

/* Sends one message; false when the socket cannot take it now or is gone. */
static bool send_message(connection* client, uint32_t type, const void* first, size_t first_size, const void* second,
                         size_t second_size) {
    cfx_helper_header header = {.type = type, .payload_size = (uint32_t)(first_size + second_size)};
    struct iovec parts[3] = {
        {.iov_base = &header, .iov_len = sizeof(header)},
        {.iov_base = (void*)first, .iov_len = first_size},
        {.iov_base = (void*)second, .iov_len = second_size},
    };
    struct msghdr message = {.msg_iov = parts, .msg_iovlen = 3};

    return sendmsg(client->fd, &message, MSG_DONTWAIT | MSG_NOSIGNAL) >= 0;
}

static bool send_catalog(connection* client, bool accepted) {
    const cfx_catalog* catalog = server.config->catalog;
    uint32_t total = accepted ? catalog->count : 0;
    uint32_t first = 0;

    do {
        uint32_t count = total - first;

        if (count > CFX_HELPER_MAX_CATALOG_PER_MESSAGE) {
            count = CFX_HELPER_MAX_CATALOG_PER_MESSAGE;
        }

        cfx_helper_catalog head = {
            .magic = CFX_HELPER_MAGIC,
            .protocol_version = CFX_HELPER_PROTOCOL_VERSION,
            .accepted = accepted ? 1 : 0,
            .access = catalog->access,
            .total = total,
            .first = first,
            .count = count,
        };
        cfx_helper_value_info entries[CFX_HELPER_MAX_CATALOG_PER_MESSAGE];

        for (uint32_t i = 0; i < count; i++) {
            entries[i] = catalog->values[first + i].info;
        }

        if (!send_message(client, CFX_HELPER_MSG_CATALOG, &head, sizeof(head), entries, count * sizeof(entries[0]))) {
            return false;
        }

        first += count;
    } while (first < total);

    return true;
}

static void arm_timer(connection* client) {
    uint64_t interval = (uint64_t)client->interval_ms * 1000000ull;
    uint64_t next = cfx_next_grid_point(now_ns(), interval);
    struct itimerspec spec = {
        .it_interval = {.tv_sec = (time_t)(interval / 1000000000ull), .tv_nsec = (long)(interval % 1000000000ull)},
        .it_value = {.tv_sec = (time_t)(next / 1000000000ull), .tv_nsec = (long)(next % 1000000000ull)},
    };

    timerfd_settime(client->timer, TFD_TIMER_ABSTIME, &spec, NULL);
}

/* Replaces the subscription. Values that stay keep their counters and their last sample. */
static bool subscribe(connection* client, uint32_t asked_ms, const uint32_t* ids, uint32_t count) {
    const cfx_catalog* catalog = server.config->catalog;

    if (count == 0) {
        end_subscription(client);
        return true;
    }

    uint8_t* seen = calloc(catalog->count > 0 ? catalog->count : 1, 1);
    uint32_t shortest = 0;

    if (seen == NULL) {
        return false;
    }

    for (uint32_t i = 0; i < count; i++) {
        if (ids[i] >= catalog->count || seen[ids[i]]) {
            free(seen);
            return false;
        }

        seen[ids[i]] = 1;

        if (catalog->values[ids[i]].info.interval_ms > shortest) {
            shortest = catalog->values[ids[i]].info.interval_ms;
        }
    }

    free(seen);

    subscribed_value* values = calloc(count, sizeof(subscribed_value));

    if (values == NULL) {
        return false;
    }

    for (uint32_t i = 0; i < count; i++) {
        subscribed_value* kept = NULL;

        for (uint32_t j = 0; j < client->count && kept == NULL; j++) {
            if (client->values[j].id == ids[i]) {
                kept = &client->values[j];
            }
        }

        if (kept != NULL) {
            values[i] = *kept;
            kept->handles[0] = kept->handles[1] = -1;
        } else {
            open_value(&values[i], ids[i]);
        }
    }

    for (uint32_t j = 0; j < client->count; j++) {
        close_value(&client->values[j]);
    }

    free(client->values);
    client->values = values;
    client->count = count;

    uint32_t granted = cfx_granted_interval_ms(asked_ms, shortest);

    if (granted != client->interval_ms) {
        /* Every value starts over on the new grid: an average spans whole intervals only. */
        client->interval_ms = granted;
        client->sequence = 0;
        client->previous_ns = 0;

        for (uint32_t i = 0; i < count; i++) {
            client->values[i].has_previous = false;
        }

        arm_timer(client);
    }

    LOG_DEBUG("client %d subscribed to %u values every %u ms (asked %u)", client->fd, count, granted, asked_ms);
    return true;
}

static void sample(connection* client) {
    uint64_t expirations;

    if (read(client->timer, &expirations, sizeof(expirations)) != (ssize_t)sizeof(expirations) || client->count == 0) {
        return;
    }

    const cfx_catalog* catalog = server.config->catalog;
    uint64_t now = now_ns();
    uint64_t interval = client->previous_ns != 0 ? now - client->previous_ns : 0;
    cfx_helper_reading readings[CFX_HELPER_MAX_SUBSCRIBED];

    register_read_count = 0;

    for (uint32_t i = 0; i < client->count; i++) {
        subscribed_value* item = &client->values[i];
        const cfx_value* value = &catalog->values[item->id];
        uint64_t current[2] = {0, 0};

        readings[i] = (cfx_helper_reading){.value = 0, .id = item->id, .status = CFX_HELPER_VALUE_UNAVAILABLE};

        if (item->error == 0 && value->method != CFX_METHOD_RATE && value->method != CFX_METHOD_RATIO) {
            int64_t number = 0;

            readings[i].status = sample_register(item, interval, &number);
            readings[i].value = readings[i].status == CFX_HELPER_VALUE_OK ? number : 0;
            continue;
        }

        if (item->error != 0 || !read_counters(item, current)) {
            item->has_previous = false;
            continue;
        }

        bool computed = false;
        int64_t number = 0;

        if (item->has_previous) {
            computed = value->method == CFX_METHOD_RATIO
                           ? cfx_ratio_value(current[0] - item->previous[0], current[1] - item->previous[1], &number)
                           : cfx_rate_value(current[0] - item->previous[0], value->scale, interval, value->info.kind,
                                            &number);
        }

        readings[i].status = computed ? CFX_HELPER_VALUE_OK : CFX_HELPER_VALUE_PENDING;
        readings[i].value = computed ? number : 0;
        item->previous[0] = current[0];
        item->previous[1] = current[1];
        item->has_previous = true;
    }

    cfx_helper_values head = {
        .time_ns = now,
        .interval_ns = interval,
        .sequence = client->sequence++,
        .count = client->count,
        .interval_ms = client->interval_ms,
    };

    client->previous_ns = now;

    if (!send_message(client, CFX_HELPER_MSG_VALUES, &head, sizeof(head), readings, client->count * sizeof(readings[0]))) {
        if (errno == EAGAIN || errno == EWOULDBLOCK) {
            LOG_DEBUG("client %d does not read; values of sequence %u dropped", client->fd, head.sequence);
        } else {
            close_connection(client, strerror(errno));
        }
    }
}

/* Handles one message; false when the client broke the protocol. */
static bool handle(connection* client, const uint8_t* data, size_t size, const char** reason) {
    cfx_helper_header header;

    if (size < sizeof(header)) {
        *reason = "a message shorter than its header";
        return false;
    }

    memcpy(&header, data, sizeof(header));

    if (header.payload_size != size - sizeof(header)) {
        *reason = "a message whose size is not the one its header says";
        return false;
    }

    const uint8_t* payload = data + sizeof(header);

    switch (header.type) {
        case CFX_HELPER_MSG_HELLO: {
            cfx_helper_hello hello;

            if (client->greeted || header.payload_size != sizeof(hello)) {
                *reason = "a second hello, or a hello of the wrong size";
                return false;
            }

            memcpy(&hello, payload, sizeof(hello));

            if (hello.magic != CFX_HELPER_MAGIC) {
                *reason = "a hello without the protocol's magic";
                return false;
            }

            if (hello.protocol_version != CFX_HELPER_PROTOCOL_VERSION) {
                send_catalog(client, false);
                *reason = "a client of another protocol version";
                return false;
            }

            client->greeted = true;

            if (!send_catalog(client, true)) {
                *reason = "the catalogue could not be sent";
                return false;
            }

            return true;
        }

        case CFX_HELPER_MSG_SUBSCRIBE: {
            cfx_helper_subscribe request;

            if (!client->greeted || header.payload_size < sizeof(request)) {
                *reason = "a subscription before the hello, or one of the wrong size";
                return false;
            }

            memcpy(&request, payload, sizeof(request));

            if (request.count > CFX_HELPER_MAX_SUBSCRIBED
                || header.payload_size != sizeof(request) + (size_t)request.count * sizeof(uint32_t)) {
                *reason = "a subscription whose size does not fit its count";
                return false;
            }

            uint32_t ids[CFX_HELPER_MAX_SUBSCRIBED];
            memcpy(ids, payload + sizeof(request), request.count * sizeof(uint32_t));

            if (!subscribe(client, request.interval_ms, ids, request.count)) {
                *reason = "a subscription to an id that is not in the catalogue, or to one twice";
                return false;
            }

            return true;
        }

        case CFX_HELPER_MSG_UNSUBSCRIBE:
            if (!client->greeted || header.payload_size != 0) {
                *reason = "an unsubscription before the hello, or one with a payload";
                return false;
            }

            end_subscription(client);
            return true;

        default:
            *reason = "a message of a type the helper does not know";
            return false;
    }
}

static void receive(connection* client) {
    for (;;) {
        ssize_t got = recv(client->fd, server.message, sizeof(server.message), MSG_DONTWAIT | MSG_TRUNC);

        if (got < 0) {
            if (errno != EAGAIN && errno != EWOULDBLOCK) {
                close_connection(client, strerror(errno));
            }

            return;
        }

        if (got == 0) {
            close_connection(client, "closed by the client");
            return;
        }

        const char* reason = NULL;

        if ((size_t)got > CFX_HELPER_MAX_MESSAGE) {
            close_connection(client, "a message larger than the protocol allows");
            return;
        }

        if (!handle(client, server.message, (size_t)got, &reason)) {
            close_connection(client, reason);
            return;
        }
    }
}

static void accept_clients(void) {
    for (;;) {
        int fd = accept4(server.config->listen_fd, NULL, NULL, SOCK_NONBLOCK | SOCK_CLOEXEC);

        if (fd < 0) {
            return;
        }

        struct ucred peer;
        socklen_t length = sizeof(peer);

        if (getsockopt(fd, SOL_SOCKET, SO_PEERCRED, &peer, &length) != 0 || peer.uid != server.config->uid) {
            LOG_WARN("refused a client of uid %d: this helper serves uid %u", length == sizeof(peer) ? (int)peer.uid : -1,
                     (unsigned)server.config->uid);
            close(fd);
            continue;
        }

        uint32_t slot = 0;

        while (slot < CFX_HELPER_MAX_CONNECTIONS && server.connections[slot].used) {
            slot++;
        }

        int timer = slot < CFX_HELPER_MAX_CONNECTIONS ? timerfd_create(CLOCK_MONOTONIC, TFD_NONBLOCK | TFD_CLOEXEC) : -1;

        if (timer < 0) {
            LOG_WARN("refused a client of pid %d: %s", (int)peer.pid,
                     slot < CFX_HELPER_MAX_CONNECTIONS ? strerror(errno) : "it would be one more than the helper serves");
            close(fd);
            continue;
        }

        connection* client = &server.connections[slot];
        memset(client, 0, sizeof(*client));
        client->used = true;
        client->fd = fd;
        client->timer = timer;
        watch(fd, tag(TAG_CONNECTION, slot));
        watch(timer, tag(TAG_TIMER, slot));

        if (server.connection_count++ == 0) {
            arm_idle(false);
        }

        LOG_INFO("client %d connected (pid %d)", fd, (int)peer.pid);
    }
}

int cfx_server_run(const cfx_server_config* config) {
    server.config = config;
    server.epoll = epoll_create1(EPOLL_CLOEXEC);
    server.idle = timerfd_create(CLOCK_MONOTONIC, TFD_NONBLOCK | TFD_CLOEXEC);

    sigset_t signals;
    sigemptyset(&signals);
    sigaddset(&signals, SIGTERM);
    sigaddset(&signals, SIGINT);
    sigprocmask(SIG_BLOCK, &signals, NULL);
    signal(SIGPIPE, SIG_IGN);
    server.signals = signalfd(-1, &signals, SFD_NONBLOCK | SFD_CLOEXEC);

    if (server.epoll < 0 || server.idle < 0 || server.signals < 0) {
        LOG_ERROR("cannot set up the event loop: %s", strerror(errno));
        return 1;
    }

    fcntl(config->listen_fd, F_SETFL, fcntl(config->listen_fd, F_GETFL) | O_NONBLOCK);
    watch(config->listen_fd, tag(TAG_LISTEN, 0));
    watch(server.signals, tag(TAG_SIGNALS, 0));
    watch(server.idle, tag(TAG_IDLE, 0));
    arm_idle(true);

    LOG_INFO("serving uid %u: %u values", (unsigned)config->uid, config->catalog->count);

    while (!server.stopping) {
        struct epoll_event events[16];
        int count = epoll_wait(server.epoll, events, 16, -1);

        if (count < 0) {
            if (errno == EINTR) {
                continue;
            }

            LOG_ERROR("epoll_wait: %s", strerror(errno));
            return 1;
        }

        for (int i = 0; i < count; i++) {
            uint32_t kind = (uint32_t)(events[i].data.u64 >> 32);
            uint32_t slot = (uint32_t)events[i].data.u64;
            connection* client = slot < CFX_HELPER_MAX_CONNECTIONS ? &server.connections[slot] : NULL;

            switch (kind) {
                case TAG_LISTEN:
                    accept_clients();
                    break;

                case TAG_SIGNALS: {
                    struct signalfd_siginfo info;

                    if (read(server.signals, &info, sizeof(info)) == (ssize_t)sizeof(info)) {
                        LOG_INFO("signal %u: leaving", info.ssi_signo);
                        server.stopping = true;
                    }

                    break;
                }

                case TAG_IDLE: {
                    uint64_t expirations;

                    if (read(server.idle, &expirations, sizeof(expirations)) == (ssize_t)sizeof(expirations)) {
                        /* A client that connected just now is served; systemd starts no second helper
                           while this one runs, so it would wait for nothing otherwise. */
                        accept_clients();

                        if (server.connection_count == 0) {
                            LOG_INFO("no client for %u ms: leaving", config->idle_exit_ms);
                            server.stopping = true;
                        }
                    }

                    break;
                }

                case TAG_CONNECTION:
                    if (client != NULL && client->used) {
                        if (events[i].events & EPOLLIN) {
                            receive(client);
                        } else if (events[i].events & (EPOLLHUP | EPOLLERR)) {
                            close_connection(client, "the connection broke");
                        }
                    }
                    break;

                case TAG_TIMER:
                    if (client != NULL && client->used) {
                        sample(client);
                    }
                    break;

                default:
                    break;
            }
        }
    }

    for (uint32_t slot = 0; slot < CFX_HELPER_MAX_CONNECTIONS; slot++) {
        close_connection(&server.connections[slot], "the helper leaves");
    }

    return 0;
}
