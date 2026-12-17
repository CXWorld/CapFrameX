/*
 * CapFrameX capture protocol, version 2: the one definition of what the Vulkan layer, the daemon
 * and the daemon's clients (the CapFrameX service) say to each other.
 *
 * Two Unix domain sockets in one directory, $HOME/.config/capframex unless CAPFRAMEX_SOCKET_DIR
 * names another one. $HOME and not $XDG_RUNTIME_DIR or /tmp: Steam's container (pressure-vessel)
 * shares the home directory with the host, the other two it does not.
 *
 *   capframex-layer.sock   SOCK_SEQPACKET  layers  -> daemon
 *   capframex-client.sock  SOCK_STREAM     clients -> daemon
 *
 * The layer side is a datagram socket on purpose. The layer runs inside the game and sends from the
 * game's present call, so it must never wait and must never be left with half a message: a
 * non-blocking send of a datagram either queues all of it or nothing. Every datagram is exactly one
 * message. The client side is a byte stream, which every runtime can read; there a message is the
 * header followed by payload_size bytes.
 *
 * Every structure consists of fixed-width fields in their natural alignment and has a size that is
 * a multiple of 8, so a 32-bit layer, a 64-bit daemon and the managed service read the same bytes.
 * All integers are in the byte order of the machine: both ends always run on the same one.
 * Text is UTF-8, zero-terminated, zero-padded.
 *
 * The service's C# definitions are checked against this file: `cfx-protocol-layout` prints every
 * size and offset, tests/protocol-layout.txt holds that output, and both a build test here and a
 * unit test of the service compare with it.
 */
#ifndef CAPFRAMEX_PROTOCOL_H
#define CAPFRAMEX_PROTOCOL_H

#include <stdint.h>

#define CFX_PROTOCOL_VERSION 2u

#define CFX_SOCKET_DIRECTORY_ENV "CAPFRAMEX_SOCKET_DIR"
#define CFX_SOCKET_DIRECTORY ".config/capframex"
#define CFX_LAYER_SOCKET_NAME "capframex-layer.sock"
#define CFX_CLIENT_SOCKET_NAME "capframex-client.sock"

/* Upper bounds a receiver enforces; a message beyond them ends the connection. */
#define CFX_MAX_LAYER_MESSAGE 8192u    /* a datagram of a layer, header included */
#define CFX_MAX_CLIENT_REQUEST 4096u   /* payload of a message a client sends */
#define CFX_MAX_CLIENT_PAYLOAD 65536u  /* payload of a message a client is sent */
#define CFX_MAX_FRAMES_PER_MESSAGE 63u

typedef enum {
    /* layer -> daemon */
    CFX_MSG_LAYER_HELLO = 0x101,      /* cfx_layer_hello; first message of a layer */
    CFX_MSG_LAYER_SWAPCHAIN = 0x102,  /* cfx_layer_swapchain; created, or destroyed */
    CFX_MSG_LAYER_FRAMES = 0x103,     /* cfx_frames_header, then count x cfx_frame */

    /* daemon -> layer */
    CFX_MSG_LAYER_WELCOME = 0x181,    /* cfx_welcome; answer to the hello */
    CFX_MSG_LAYER_STREAM = 0x182,     /* cfx_layer_stream; whether anybody wants this process' frames */

    /* client -> daemon */
    CFX_MSG_CLIENT_HELLO = 0x201,       /* cfx_client_hello; first message of a client */
    CFX_MSG_CLIENT_SUBSCRIBE = 0x202,   /* cfx_process_ref; frames of this process, please */
    CFX_MSG_CLIENT_UNSUBSCRIBE = 0x203, /* cfx_process_ref */

    /* daemon -> client */
    CFX_MSG_CLIENT_WELCOME = 0x281,   /* cfx_welcome; answer to the hello */
    CFX_MSG_PROCESS = 0x282,          /* cfx_process_info; a process with the layer, new or changed */
    CFX_MSG_PROCESS_GONE = 0x283,     /* cfx_process_ref; its layer disconnected */
    CFX_MSG_FRAMES = 0x284,           /* cfx_client_frames_header, then count x cfx_frame */
} cfx_message_type;

/* Precedes every message. */
typedef struct {
    uint32_t type;          /* cfx_message_type */
    uint32_t payload_size;  /* bytes after this header */
    uint64_t timestamp_ns;  /* when it was sent, CLOCK_MONOTONIC */
} cfx_message_header;

/* The layer introduces itself. Who it is, the daemon asks the kernel (SO_PEERCRED), not the layer. */
typedef struct {
    uint32_t protocol_version;     /* CFX_PROTOCOL_VERSION */
    uint32_t layer_version;        /* CFX_LAYER_VERSION of the build */
    int32_t pid;                   /* getpid() as the layer sees it; differs from the daemon's
                                      view inside a PID namespace */
    uint32_t pointer_bits;         /* 32 or 64 */
    uint32_t api_version;          /* VkApplicationInfo of the latest instance, 0 without one */
    uint32_t engine_version;
    uint32_t application_version;
    uint32_t reserved;
    char application_name[128];    /* DXVK and vkd3d-proton put the game's .exe here */
    char engine_name[64];          /* "DXVK", "vkd3d", an engine's name, or empty */
} cfx_layer_hello;

#define CFX_SWAPCHAIN_DESTROYED 0u
#define CFX_SWAPCHAIN_CREATED 1u

/* A swap chain of the process. Sent when it is created and destroyed, and again after a reconnect. */
typedef struct {
    uint32_t swapchain_id;     /* the layer's own number, unique within the process */
    uint32_t state;            /* CFX_SWAPCHAIN_CREATED or CFX_SWAPCHAIN_DESTROYED */
    uint32_t width;
    uint32_t height;
    uint32_t format;           /* VkFormat */
    uint32_t color_space;      /* VkColorSpaceKHR */
    uint32_t present_mode;     /* VkPresentModeKHR the application asked for */
    uint32_t min_image_count;
    uint32_t vendor_id;        /* of the device it belongs to */
    uint32_t device_id;
    uint32_t driver_version;
    uint32_t reserved;
    char gpu_name[256];
} cfx_layer_swapchain;

/* Precedes the frames of a CFX_MSG_LAYER_FRAMES message. */
typedef struct {
    uint32_t count;    /* frames that follow, 1..CFX_MAX_FRAMES_PER_MESSAGE */
    uint32_t dropped;  /* frames of this process the layer had to throw away since its last
                          message that got through, because the daemon did not read */
} cfx_frames_header;

/*
 * One present of one swap chain. All times are CLOCK_MONOTONIC in nanoseconds, taken inside the
 * game around its vkQueuePresentKHR call, so nothing on the way to the reader changes them.
 *
 *   time between presents = present_start_ns - previous_start_ns
 *   time in the present call = present_end_ns - present_start_ns
 *   CPU time of the frame = present_start_ns - previous_end_ns
 *
 * The first present of a swap chain has no previous one and is not sent; a swap chain created
 * with an oldSwapchain continues that one's times.
 */
typedef struct {
    uint64_t frame_number;        /* presents of this swap chain so far; a gap is a lost frame */
    uint64_t present_start_ns;    /* vkQueuePresentKHR was entered */
    uint64_t present_end_ns;      /* vkQueuePresentKHR returned */
    uint64_t previous_start_ns;   /* the same two of the swap chain's previous present */
    uint64_t previous_end_ns;
    uint64_t displayed_ns;        /* when the frame reached the screen; 0: not measured */
    uint64_t render_complete_ns;  /* when the GPU finished it; 0: not measured */
    uint32_t swapchain_id;
    uint32_t flags;               /* reserved, 0 */
} cfx_frame;

/* The daemon's answer to either hello. */
typedef struct {
    uint32_t protocol_version;  /* the daemon's */
    uint32_t accepted;          /* 0: the versions do not fit, the daemon closes the connection */
    uint32_t daemon_version;    /* CFX_DAEMON_VERSION of the build */
    uint32_t reserved;
} cfx_welcome;

/* Whether the layer is to send frames. A layer starts silent and stays so until told otherwise. */
typedef struct {
    uint32_t enabled;
    uint32_t reserved;
} cfx_layer_stream;

typedef struct {
    uint32_t protocol_version;  /* CFX_PROTOCOL_VERSION */
    uint32_t reserved;
} cfx_client_hello;

/* Names a process: subscribe, unsubscribe, gone. */
typedef struct {
    int32_t pid;
    uint32_t reserved;
} cfx_process_ref;

/* Precedes the frames of a CFX_MSG_FRAMES message. */
typedef struct {
    int32_t pid;       /* the process, as cfx_process_info names it */
    uint32_t count;
    uint32_t dropped;  /* as in cfx_frames_header */
    uint32_t reserved;
} cfx_client_frames_header;

#define CFX_PROCESS_WINE 1u  /* the executable is Wine's loader; name is the Windows program */

/* A process that has the layer loaded and connected, as the daemon knows it. */
typedef struct {
    int32_t pid;                /* as the kernel names the layer's peer to the daemon */
    int32_t layer_pid;          /* as the layer named itself */
    uint32_t flags;             /* CFX_PROCESS_* */
    uint32_t layer_version;
    uint32_t pointer_bits;
    uint32_t swapchain_count;   /* live swap chains; the fields below describe the newest one */
    uint32_t width;
    uint32_t height;
    uint32_t format;
    uint32_t color_space;
    uint32_t present_mode;
    uint32_t min_image_count;
    uint32_t vendor_id;
    uint32_t device_id;
    uint32_t driver_version;
    uint32_t api_version;
    uint32_t engine_version;
    uint32_t application_version;
    char name[256];             /* file name of the program: of the executable, or under Wine of
                                   the Windows program it runs */
    char executable_path[4096]; /* /proc/<pid>/exe; under Wine that is Wine's loader */
    char program_path[4096];    /* under Wine: the Windows program as a path of this system, when
                                   its drive could be followed to a file; empty otherwise */
    char application_name[128]; /* from the layer's hello */
    char engine_name[64];
    char gpu_name[256];
    char launcher[256];         /* what started it, outermost first: "Steam > Proton" */
} cfx_process_info;

_Static_assert(sizeof(cfx_message_header) == 16, "cfx_message_header");
_Static_assert(sizeof(cfx_layer_hello) == 224, "cfx_layer_hello");
_Static_assert(sizeof(cfx_layer_swapchain) == 304, "cfx_layer_swapchain");
_Static_assert(sizeof(cfx_frames_header) == 8, "cfx_frames_header");
_Static_assert(sizeof(cfx_frame) == 64, "cfx_frame");
_Static_assert(sizeof(cfx_welcome) == 16, "cfx_welcome");
_Static_assert(sizeof(cfx_layer_stream) == 8, "cfx_layer_stream");
_Static_assert(sizeof(cfx_client_hello) == 8, "cfx_client_hello");
_Static_assert(sizeof(cfx_process_ref) == 8, "cfx_process_ref");
_Static_assert(sizeof(cfx_client_frames_header) == 16, "cfx_client_frames_header");
_Static_assert(sizeof(cfx_process_info) == 9224, "cfx_process_info");
_Static_assert(sizeof(cfx_message_header) + sizeof(cfx_frames_header)
                   + CFX_MAX_FRAMES_PER_MESSAGE * sizeof(cfx_frame) <= CFX_MAX_LAYER_MESSAGE,
               "a full frame message fits a layer datagram");

#endif /* CAPFRAMEX_PROTOCOL_H */
