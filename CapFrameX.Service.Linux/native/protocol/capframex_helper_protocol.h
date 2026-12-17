/*
 * CapFrameX telemetry helper protocol, version 1: what the CapFrameX service and the privileged
 * telemetry helper (capframex-telemetry-helper) say to each other.
 *
 * The helper reads the few values the kernel keeps from an ordinary user - the RAPL energy
 * counters and the Intel GPU's engine counters through perf, and (the low-level helper) a fixed
 * table of model-specific registers - and hands out averages over intervals it times itself. It is
 * started by systemd through socket activation, one instance per user, and leaves 10 s after its
 * last client.
 *
 *   /run/capframex-telemetry-helper/<uid>/helper.sock     perf counters (CAP_PERFMON)
 *   /run/capframex-telemetry-helper/<uid>/lowlevel.sock   registers (CAP_SYS_RAWIO, CAP_DAC_READ_SEARCH)
 *
 * Both are SOCK_SEQPACKET: every message is one datagram, a header and its payload. The socket
 * belongs to the user (mode 0600), and the helper checks the peer's uid once more.
 *
 *   client                                  helper
 *   HELLO (magic, version)          ->
 *                                   <-      CATALOG, as many as the values need: the values this
 *                                           machine has, each with an id
 *   SUBSCRIBE (interval, ids)       ->      replaces the connection's subscription
 *                                   <-      VALUES, once per interval, on the helper's own timer
 *   UNSUBSCRIBE                     ->      ends it; so does closing the connection
 *
 * Anything else - an unknown type, a size that does not fit the type, an id that is not in the
 * catalogue, a SUBSCRIBE before the HELLO - ends the connection.
 *
 * Slowly, and no raw counters: the kernel closed the energy counters to ordinary users because
 * reading them fast leaks what other programs compute (PLATYPUS, CVE-2020-8694). So the helper
 * samples at the interval asked for but never under CFX_HELPER_MIN_INTERVAL_MS - registers never
 * under CFX_HELPER_REGISTER_INTERVAL_MS - on a grid of CLOCK_MONOTONIC that no client chooses the
 * phase of. A counter's value is the average over one whole interval between two grid points, a
 * register's the value it decodes at the sample, rounded to its kind's unit. No message carries a
 * counter or a register.
 *
 * Every structure consists of fixed-width little-endian fields in their natural alignment and has
 * a size that is a multiple of 8. The service's C# definitions are checked against this file:
 * `cfx-helper-protocol-layout` prints every size and offset, tests/helper-protocol-layout.txt
 * holds that output, and both a build test here and a unit test of the service compare with it.
 */
#ifndef CAPFRAMEX_HELPER_PROTOCOL_H
#define CAPFRAMEX_HELPER_PROTOCOL_H

#include <stdint.h>

#if defined(__BYTE_ORDER__) && __BYTE_ORDER__ != __ORDER_LITTLE_ENDIAN__
#error "the telemetry helper protocol is little-endian, and so is every machine the helper reads"
#endif

#define CFX_HELPER_PROTOCOL_VERSION 1u
#define CFX_HELPER_MAGIC 0x50484643u /* "CFHP" */

#define CFX_HELPER_SOCKET_DIRECTORY "/run/capframex-telemetry-helper"
#define CFX_HELPER_SOCKET_NAME "helper.sock"
#define CFX_HELPER_LOWLEVEL_SOCKET_NAME "lowlevel.sock"

#define CFX_HELPER_MAX_MESSAGE 16384u        /* a datagram, header included */
#define CFX_HELPER_MAX_CATALOG_PER_MESSAGE 64u
#define CFX_HELPER_MAX_SUBSCRIBED 512u       /* ids of one subscription */
#define CFX_HELPER_MIN_INTERVAL_MS 100u      /* nobody gets values more often */
#define CFX_HELPER_MAX_INTERVAL_MS 60000u
#define CFX_HELPER_REGISTER_INTERVAL_MS 1000u /* a register read wakes its core */
#define CFX_HELPER_MAX_CONNECTIONS 4u
#define CFX_HELPER_IDLE_EXIT_MS 10000u       /* the helper leaves this long after its last client */

typedef enum {
    /* client -> helper */
    CFX_HELPER_MSG_HELLO = 0x01,       /* cfx_helper_hello */
    CFX_HELPER_MSG_SUBSCRIBE = 0x02,   /* cfx_helper_subscribe, then count x uint32_t id */
    CFX_HELPER_MSG_UNSUBSCRIBE = 0x03, /* no payload */

    /* helper -> client */
    CFX_HELPER_MSG_CATALOG = 0x81, /* cfx_helper_catalog, then count x cfx_helper_value_info */
    CFX_HELPER_MSG_VALUES = 0x82,  /* cfx_helper_values, then count x cfx_helper_reading */
} cfx_helper_message_type;

/* What a value is, and the unit of cfx_helper_reading.value for it. */
typedef enum {
    CFX_HELPER_KIND_POWER = 1,     /* 0.01 W */
    CFX_HELPER_KIND_SHARE = 2,     /* 0.1 % of the time */
    CFX_HELPER_KIND_FREQUENCY = 3, /* MHz */
    CFX_HELPER_KIND_VOLTAGE = 4,   /* mV */
    CFX_HELPER_KIND_FLAG = 5,      /* 1 when a condition held at the sample, else 0 */
} cfx_helper_kind;

/* Where a value comes from. */
typedef enum {
    CFX_HELPER_SOURCE_RAPL = 1,     /* perf's "power" PMU; name is the event: "energy-pkg" */
    CFX_HELPER_SOURCE_I915 = 2,     /* the i915 PMU of the device: "rcs0-busy", "actual-frequency" */
    CFX_HELPER_SOURCE_XE = 3,       /* the xe PMU of the device: "rcs0-busy", "gt0-c6-residency" */
    CFX_HELPER_SOURCE_REGISTER = 4, /* a model-specific register, decoded: "core-vid", "bus-clock" */
    CFX_HELPER_SOURCE_KERNEL = 5,   /* a file only root may read: "uncore-clock" */
} cfx_helper_source;

/* Bits of cfx_helper_catalog.access: what this helper reads. */
#define CFX_HELPER_ACCESS_PERF 1u      /* perf counters: stage 1 */
#define CFX_HELPER_ACCESS_REGISTERS 2u /* registers and root's files: stage 2 */

/* Values of cfx_helper_reading.status. */
#define CFX_HELPER_VALUE_OK 0u
#define CFX_HELPER_VALUE_PENDING 1u     /* an average whose first interval has not ended: nothing to average yet */
#define CFX_HELPER_VALUE_UNAVAILABLE 2u /* the counter or the register could not be opened or read */

/* Precedes every message. */
typedef struct {
    uint32_t type;         /* cfx_helper_message_type */
    uint32_t payload_size; /* bytes after this header */
} cfx_helper_header;

typedef struct {
    uint32_t magic;            /* CFX_HELPER_MAGIC */
    uint32_t protocol_version; /* CFX_HELPER_PROTOCOL_VERSION */
} cfx_helper_hello;

/* Precedes the entries of a CATALOG message. The first one answers the hello. */
typedef struct {
    uint32_t magic;            /* CFX_HELPER_MAGIC */
    uint32_t protocol_version; /* the helper's */
    uint32_t accepted;         /* 0: the versions do not fit; no entries, and the helper closes */
    uint32_t access;           /* CFX_HELPER_ACCESS_* */
    uint32_t total;            /* values in the catalogue */
    uint32_t first;            /* index of this message's first entry */
    uint32_t count;            /* entries in this message */
    uint32_t reserved;
} cfx_helper_catalog;

/* One value the helper can read. */
typedef struct {
    uint32_t id;          /* what SUBSCRIBE and VALUES name it by; valid for the connection */
    uint32_t kind;        /* cfx_helper_kind */
    uint32_t source;      /* cfx_helper_source */
    int32_t package;      /* the processor package it belongs to, -1 for none */
    int32_t cpu;          /* the logical CPU of a per-core value, -1 for none */
    uint32_t interval_ms; /* the shortest interval it is sampled at */
    uint32_t reserved[2];
    char device[32];      /* PCI address of a GPU, "0000:00:02.0"; empty for the processor */
    char name[64];        /* the value within its source and device */
} cfx_helper_value_info;

/* Replaces the subscription of the connection; count 0 ends it as UNSUBSCRIBE does. */
typedef struct {
    uint32_t interval_ms; /* asked for; the helper grants at least CFX_HELPER_MIN_INTERVAL_MS */
    uint32_t count;       /* ids that follow, at most CFX_HELPER_MAX_SUBSCRIBED */
} cfx_helper_subscribe;

/* Precedes the readings of a VALUES message. */
typedef struct {
    uint64_t time_ns;     /* CLOCK_MONOTONIC when the interval ended */
    uint64_t interval_ns; /* how long it was; 0 in the first message of a subscription */
    uint32_t sequence;    /* messages of this subscription before this one */
    uint32_t count;       /* readings that follow */
    uint32_t interval_ms; /* the interval granted */
    uint32_t reserved;
} cfx_helper_values;

typedef struct {
    int64_t value;   /* in the unit of the value's kind; 0 unless status is OK */
    uint32_t id;
    uint32_t status; /* CFX_HELPER_VALUE_* */
} cfx_helper_reading;

_Static_assert(sizeof(cfx_helper_header) == 8, "cfx_helper_header");
_Static_assert(sizeof(cfx_helper_hello) == 8, "cfx_helper_hello");
_Static_assert(sizeof(cfx_helper_catalog) == 32, "cfx_helper_catalog");
_Static_assert(sizeof(cfx_helper_value_info) == 128, "cfx_helper_value_info");
_Static_assert(sizeof(cfx_helper_subscribe) == 8, "cfx_helper_subscribe");
_Static_assert(sizeof(cfx_helper_values) == 32, "cfx_helper_values");
_Static_assert(sizeof(cfx_helper_reading) == 16, "cfx_helper_reading");
_Static_assert(sizeof(cfx_helper_header) + sizeof(cfx_helper_catalog)
                   + CFX_HELPER_MAX_CATALOG_PER_MESSAGE * sizeof(cfx_helper_value_info) <= CFX_HELPER_MAX_MESSAGE,
               "a full catalogue message fits a datagram");
_Static_assert(sizeof(cfx_helper_header) + sizeof(cfx_helper_values)
                   + CFX_HELPER_MAX_SUBSCRIBED * sizeof(cfx_helper_reading) <= CFX_HELPER_MAX_MESSAGE,
               "the values of a full subscription fit a datagram");
_Static_assert(sizeof(cfx_helper_header) + sizeof(cfx_helper_subscribe)
                   + CFX_HELPER_MAX_SUBSCRIBED * sizeof(uint32_t) <= CFX_HELPER_MAX_MESSAGE,
               "a full subscription fits a datagram");

#endif /* CAPFRAMEX_HELPER_PROTOCOL_H */
