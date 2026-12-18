/*
 * CapFrameX overlay protocol, version 1: how an overlay gets from the CapFrameX service, by way of
 * the daemon, into the Vulkan layer that draws it inside a game.
 *
 * It uses the two sockets and the message header of the capture protocol (capframex_protocol.h);
 * the first message of a connection decides which of the two it speaks. A peer of the capture
 * protocol notices nothing of this one, and a daemon from before it closes a connection that
 * begins with one of these hellos, which tells the peer that it is too old. Both sides of the
 * protocol are versioned by CFX_OVERLAY_PROTOCOL_VERSION alone.
 *
 * The service is the one publisher. It says what is shown (a scene: a design and its pictures), where
 * (a process), how (options) and, once per overlay refresh, the values. The daemon keeps the latest
 * of each and puts it into shared memory; the layers read it there:
 *
 *   the overlay block   one for all overlay layers, read-only for them, handed over with the welcome.
 *                       cfx_overlay_state, the values, then one cfx_overlay_slot per layer.
 *   a scene             a sealed memory file, handed over when a layer asks for it. Immutable.
 *
 * A layer is loaded into every Vulkan program, so what it costs a program that no overlay is for is
 * the point of the slot: the layer compares the eight bytes of its slot with the ones it found at
 * the welcome, once per present, and does nothing else while they are the same. They change when
 * the service selects its process. They also change when the daemon ends, however it ends: the
 * second half is a futex the daemon's thread owns by way of its robust list, so the kernel marks it.
 *
 * The rules of the capture protocol hold here too: fixed-width fields in natural alignment, sizes
 * that are multiples of 8, the machine's byte order, zero-terminated and zero-padded UTF-8, and
 * every length is checked by whoever receives it. capframex_overlay_protocol.h is copied into the
 * repository of the overlay layer (CapFrameX.OSD); tests/overlay-protocol-layout.txt is what both
 * sides and the service's C# definitions are compared with.
 */
#ifndef CAPFRAMEX_OVERLAY_PROTOCOL_H
#define CAPFRAMEX_OVERLAY_PROTOCOL_H

#include <stdint.h>

#define CFX_OVERLAY_PROTOCOL_VERSION 1u

/* Upper bounds a receiver enforces. */
#define CFX_OVERLAY_MAX_REQUEST 65536u      /* payload of a message the service sends */
#define CFX_OVERLAY_MAX_VALUES 61440u       /* bytes of the values */
#define CFX_OVERLAY_MAX_TEMPLATE 1048576u   /* bytes of a scene's template */
#define CFX_OVERLAY_MAX_IMAGES 64u          /* pictures of a scene */
#define CFX_OVERLAY_MAX_IMAGE_SIDE 2048u    /* width and height of a picture */
#define CFX_OVERLAY_MAX_SCENE 68157440u     /* a whole scene file: 65 MiB */
#define CFX_OVERLAY_MAX_LAYERS 512u         /* slots of the block */

typedef enum {
    /* layer -> daemon */
    CFX_MSG_OVERLAY_LAYER_HELLO = 0x301,   /* cfx_overlay_layer_hello; first message of an overlay layer */
    CFX_MSG_OVERLAY_SCENE_REQUEST = 0x302, /* cfx_overlay_scene_ref; the scene the state names, please */
    CFX_MSG_OVERLAY_REPORT = 0x303,        /* cfx_overlay_report; what the layer does with the overlay */

    /* daemon -> layer */
    CFX_MSG_OVERLAY_LAYER_WELCOME = 0x381, /* cfx_overlay_layer_welcome, with the block's descriptor */
    CFX_MSG_OVERLAY_SCENE = 0x382,         /* cfx_overlay_scene_ref, with the scene's descriptor; without
                                              one when that scene is no longer the current one */

    /* service -> daemon */
    CFX_MSG_OVERLAY_CLIENT_HELLO = 0x401,  /* cfx_overlay_client_hello; first message of the publisher */
    CFX_MSG_OVERLAY_TARGET = 0x402,        /* cfx_overlay_target */
    CFX_MSG_OVERLAY_OPTIONS = 0x403,       /* cfx_overlay_options */
    CFX_MSG_OVERLAY_VALUES = 0x404,        /* cfx_overlay_revision, then the values' bytes */
    CFX_MSG_OVERLAY_SCENE_BEGIN = 0x405,   /* cfx_overlay_scene_ref; size 0: no scene any more */
    CFX_MSG_OVERLAY_SCENE_DATA = 0x406,    /* the next bytes of the scene file */
    CFX_MSG_OVERLAY_SCENE_END = 0x407,     /* cfx_overlay_revision; the scene is complete and current */

    /* daemon -> service */
    CFX_MSG_OVERLAY_CLIENT_WELCOME = 0x481, /* cfx_overlay_client_welcome */
    CFX_MSG_OVERLAY_PROCESS = 0x482,        /* cfx_overlay_process; a process with the overlay layer, new
                                               or changed */
    CFX_MSG_OVERLAY_PROCESS_GONE = 0x483,   /* cfx_overlay_process_ref */
} cfx_overlay_message_type;

/* ---- what the service says ------------------------------------------------------------------ */

typedef struct {
    uint32_t overlay_version;   /* CFX_OVERLAY_PROTOCOL_VERSION */
    uint32_t reserved;
} cfx_overlay_client_hello;

typedef struct {
    uint32_t overlay_version;   /* the daemon's */
    uint32_t accepted;          /* 0: the versions do not fit, the daemon closes the connection */
    uint32_t daemon_version;
    uint32_t reserved;
} cfx_overlay_client_welcome;

/* Which process shows the overlay, and whether it is visible there. */
typedef struct {
    int32_t pid;                /* as the kernel names the layer's peer to the daemon; 0: none */
    uint32_t visible;
} cfx_overlay_target;

#define CFX_OVERLAY_ANCHOR_TOP_LEFT 0u
#define CFX_OVERLAY_ANCHOR_TOP_RIGHT 1u
#define CFX_OVERLAY_ANCHOR_BOTTOM_LEFT 2u
#define CFX_OVERLAY_ANCHOR_BOTTOM_RIGHT 3u
#define CFX_OVERLAY_ANCHOR_TOP_CENTER 4u
#define CFX_OVERLAY_MAX_MARGIN 8192u
#define CFX_OVERLAY_MIN_ZOOM 50u
#define CFX_OVERLAY_MAX_ZOOM 250u

#define CFX_OVERLAY_OPTION_RESOLUTION_SCALE 1u /* size and margins follow the target's height, 1080 = 100 % */

typedef struct {
    uint32_t zoom_percent;      /* CFX_OVERLAY_MIN_ZOOM..CFX_OVERLAY_MAX_ZOOM */
    uint32_t anchor;            /* CFX_OVERLAY_ANCHOR_*; a scene may place itself */
    uint32_t margin_x;          /* pixels from the anchored corner */
    uint32_t margin_y;
    uint32_t flags;             /* CFX_OVERLAY_OPTION_* */
    uint32_t reserved;
} cfx_overlay_options;

typedef struct {
    uint64_t revision;          /* counted by the service; a new one is new content */
} cfx_overlay_revision;

typedef struct {
    uint64_t revision;
    uint32_t size;              /* bytes of the scene file */
    uint32_t reserved;
} cfx_overlay_scene_ref;

/* ---- the scene file -------------------------------------------------------------------------- */

#define CFX_OVERLAY_SCENE_MAGIC 0x31535843u /* 'C' 'X' 'S' '1' */

/*
 * The header, image_count x cfx_overlay_image, the template, the pictures' pixels. The template is
 * a CapFrameX.OSD template (JSON, UTF-8, not terminated) whose picture widgets name a picture as
 * "resource:<index>" where the design had embedded it: whoever draws in a game decodes nothing.
 */
typedef struct {
    uint32_t magic;             /* CFX_OVERLAY_SCENE_MAGIC */
    uint32_t overlay_version;
    uint64_t revision;
    uint32_t template_offset;
    uint32_t template_size;     /* 1..CFX_OVERLAY_MAX_TEMPLATE */
    uint32_t image_count;       /* 0..CFX_OVERLAY_MAX_IMAGES */
    uint32_t reserved;
} cfx_overlay_scene;

typedef struct {
    uint32_t width;             /* 1..CFX_OVERLAY_MAX_IMAGE_SIDE */
    uint32_t height;
    uint32_t offset;            /* of width * height * 4 bytes: B, G, R, A, the colours multiplied by A,
                                   rows from the top without gaps; a multiple of 4 */
    uint32_t reserved;
} cfx_overlay_image;

/* ---- the overlay block ------------------------------------------------------------------------ */

#define CFX_OVERLAY_BLOCK_MAGIC 0x31425843u /* 'C' 'X' 'B' '1' */

/*
 * The current state. The daemon makes `sequence` odd, writes, and makes it even again; a reader
 * that saw an odd or a changed sequence reads again later.
 */
typedef struct {
    uint32_t magic;             /* CFX_OVERLAY_BLOCK_MAGIC */
    uint32_t overlay_version;
    uint32_t sequence;
    uint32_t values_size;       /* bytes of the values behind this structure */
    uint64_t scene_revision;    /* 0: no scene */
    uint64_t values_revision;   /* 0: no values yet */
    uint64_t written_ns;        /* CLOCK_MONOTONIC of the last values */
    cfx_overlay_options options;
    uint32_t scene_size;
    uint32_t reserved[23];
} cfx_overlay_state;

/* What the slot of a layer says about its process. */
#define CFX_OVERLAY_IDLE 0u     /* no overlay for this process */
#define CFX_OVERLAY_SHOWN 1u    /* this process shows the overlay */
#define CFX_OVERLAY_HIDDEN 2u   /* this process is the target, the overlay is switched off for now */

#define CFX_OVERLAY_OWNER_DIED 0x40000000u /* FUTEX_OWNER_DIED */

typedef struct {
    uint32_t state;             /* CFX_OVERLAY_IDLE, _SHOWN, _HIDDEN */
    uint32_t owner;             /* the daemon's thread; the kernel sets CFX_OVERLAY_OWNER_DIED in it */
    uint64_t links[7];          /* the daemon's own, of no meaning to anybody else */
} cfx_overlay_slot;

#define CFX_OVERLAY_VALUES_OFFSET 160u
#define CFX_OVERLAY_SLOTS_OFFSET 61632u
#define CFX_OVERLAY_BLOCK_SIZE 94400u

/* ---- what the layer says ---------------------------------------------------------------------- */

typedef struct {
    uint32_t overlay_version;   /* CFX_OVERLAY_PROTOCOL_VERSION */
    uint32_t layer_version;
    int32_t pid;                /* getpid() as the layer sees it */
    uint32_t pointer_bits;
} cfx_overlay_layer_hello;

typedef struct {
    uint32_t overlay_version;   /* the daemon's */
    uint32_t accepted;          /* 0: the versions do not fit; no descriptor, the connection closes */
    uint32_t daemon_version;
    uint32_t slot;              /* the layer's own, below CFX_OVERLAY_MAX_LAYERS */
} cfx_overlay_layer_welcome;

#define CFX_OVERLAY_REPORT_DRAWING 1u   /* the overlay is composited into the process' presents */
#define CFX_OVERLAY_REPORT_HIDDEN 2u    /* it was, and is hidden now */
#define CFX_OVERLAY_REPORT_REJECTED 3u  /* the scene cannot be used; the previous one stays */
#define CFX_OVERLAY_REPORT_FAILED 4u    /* the layer cannot composite into this process */

/* Sent when it changes. */
typedef struct {
    uint32_t state;             /* CFX_OVERLAY_REPORT_* */
    uint32_t width;             /* of the swap chain the overlay was last composited into */
    uint32_t height;
    uint32_t reserved;
    uint64_t scene_revision;    /* the scene the state is about */
    char detail[104];           /* why, for a person; empty when there is nothing to say */
} cfx_overlay_report;

/* ---- what the daemon tells the service about the layers ---------------------------------------- */

typedef struct {
    int32_t pid;
    int32_t layer_pid;          /* as the layer named itself */
    uint32_t layer_version;
    uint32_t pointer_bits;
    cfx_overlay_report report;  /* all zero until the layer sent one */
} cfx_overlay_process;

typedef struct {
    int32_t pid;
    uint32_t reserved;
} cfx_overlay_process_ref;

_Static_assert(sizeof(cfx_overlay_client_hello) == 8, "cfx_overlay_client_hello");
_Static_assert(sizeof(cfx_overlay_client_welcome) == 16, "cfx_overlay_client_welcome");
_Static_assert(sizeof(cfx_overlay_target) == 8, "cfx_overlay_target");
_Static_assert(sizeof(cfx_overlay_options) == 24, "cfx_overlay_options");
_Static_assert(sizeof(cfx_overlay_revision) == 8, "cfx_overlay_revision");
_Static_assert(sizeof(cfx_overlay_scene_ref) == 16, "cfx_overlay_scene_ref");
_Static_assert(sizeof(cfx_overlay_scene) == 32, "cfx_overlay_scene");
_Static_assert(sizeof(cfx_overlay_image) == 16, "cfx_overlay_image");
_Static_assert(sizeof(cfx_overlay_state) == CFX_OVERLAY_VALUES_OFFSET, "cfx_overlay_state");
_Static_assert(sizeof(cfx_overlay_slot) == 64, "cfx_overlay_slot");
_Static_assert(CFX_OVERLAY_VALUES_OFFSET + CFX_OVERLAY_MAX_VALUES <= CFX_OVERLAY_SLOTS_OFFSET
                   && CFX_OVERLAY_SLOTS_OFFSET % sizeof(cfx_overlay_slot) == 0
                   && CFX_OVERLAY_SLOTS_OFFSET + CFX_OVERLAY_MAX_LAYERS * sizeof(cfx_overlay_slot)
                          == CFX_OVERLAY_BLOCK_SIZE,
               "the parts of the overlay block follow each other");
_Static_assert(sizeof(cfx_overlay_layer_hello) == 16, "cfx_overlay_layer_hello");
_Static_assert(sizeof(cfx_overlay_layer_welcome) == 16, "cfx_overlay_layer_welcome");
_Static_assert(sizeof(cfx_overlay_report) == 128, "cfx_overlay_report");
_Static_assert(sizeof(cfx_overlay_process) == 144, "cfx_overlay_process");
_Static_assert(sizeof(cfx_overlay_process_ref) == 8, "cfx_overlay_process_ref");
_Static_assert(sizeof(cfx_overlay_revision) + CFX_OVERLAY_MAX_VALUES <= CFX_OVERLAY_MAX_REQUEST,
               "the values fit one message");

#endif /* CAPFRAMEX_OVERLAY_PROTOCOL_H */
