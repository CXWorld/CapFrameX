#define _GNU_SOURCE
#include "overlay.h"

#include <errno.h>
#include <fcntl.h>
#include <linux/futex.h>
#include <stdatomic.h>
#include <stdio.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/syscall.h>
#include <time.h>
#include <unistd.h>

#include "log.h"

#define CFX_SCENE_SEALS (F_SEAL_SEAL | F_SEAL_SHRINK | F_SEAL_GROW | F_SEAL_WRITE)
#define CFX_BLOCK_SEALS (F_SEAL_SEAL | F_SEAL_SHRINK | F_SEAL_GROW)

/*
 * The robust list of this thread: the kernel walks it when the thread ends, SIGKILL included, and
 * sets FUTEX_OWNER_DIED in every futex on it that holds the thread's id. The nodes lie in the
 * slots, at a fixed distance from their futexes, as the kernel asks for.
 */
static struct robust_list_head robust_head;

static struct {
    uint8_t* block;      /* mapped for writing */
    int block_fd;        /* for reading only, what the layers get */
    int32_t pids[CFX_OVERLAY_MAX_LAYERS]; /* 0: the slot is free */
    cfx_overlay_target target;
    int scene_fd;        /* sealed; -1: none */
    cfx_overlay_scene_ref scene;
    int incoming_fd;     /* a scene on its way; -1: none */
    cfx_overlay_scene_ref incoming;
    uint32_t incoming_size;
} overlay = {.block_fd = -1, .scene_fd = -1, .incoming_fd = -1};

_Static_assert(sizeof(struct robust_list) <= sizeof(((cfx_overlay_slot*)0)->links), "a slot holds a robust list node");
_Static_assert(FUTEX_OWNER_DIED == CFX_OVERLAY_OWNER_DIED, "CFX_OVERLAY_OWNER_DIED");

static cfx_overlay_state* state(void) {
    return (cfx_overlay_state*)(void*)overlay.block;
}

static cfx_overlay_slot* slots(void) {
    return (cfx_overlay_slot*)(void*)(overlay.block + CFX_OVERLAY_SLOTS_OFFSET);
}

static uint64_t now_ns(void) {
    struct timespec time;
    clock_gettime(CLOCK_MONOTONIC, &time);
    return (uint64_t)time.tv_sec * 1000000000ull + (uint64_t)time.tv_nsec;
}

static void close_descriptor(int* fd) {
    if (*fd >= 0) {
        close(*fd);
        *fd = -1;
    }
}

/* Around every change of the state and the values: readers of another process see an odd sequence
 * meanwhile. */
static void begin_write(void) {
    atomic_store_explicit((_Atomic uint32_t*)&state()->sequence, state()->sequence + 1, memory_order_relaxed);
    atomic_thread_fence(memory_order_seq_cst);
}

static void end_write(void) {
    atomic_store_explicit((_Atomic uint32_t*)&state()->sequence, state()->sequence + 1, memory_order_release);
}

/* What every slot says follows from the target. */
static void update_slot(uint32_t index) {
    const bool selected = overlay.pids[index] != 0 && overlay.pids[index] == overlay.target.pid;
    const uint32_t value = !selected ? CFX_OVERLAY_IDLE : overlay.target.visible ? CFX_OVERLAY_SHOWN : CFX_OVERLAY_HIDDEN;

    atomic_store_explicit((_Atomic uint32_t*)&slots()[index].state, value, memory_order_release);
}

static void update_slots(void) {
    for (uint32_t index = 0; index < CFX_OVERLAY_MAX_LAYERS; index++) {
        update_slot(index);
    }
}

static const cfx_overlay_options default_options = {
    .zoom_percent = 100,
    .anchor = CFX_OVERLAY_ANCHOR_TOP_LEFT,
    .margin_x = 30,
    .margin_y = 30,
};

/* Puts this thread behind every slot. */
static void own_slots(void) {
    const uint32_t thread = (uint32_t)syscall(SYS_gettid);
    struct robust_list* previous = &robust_head.list;

    for (uint32_t index = 0; index < CFX_OVERLAY_MAX_LAYERS; index++) {
        struct robust_list* node = (struct robust_list*)(void*)slots()[index].links;

        atomic_store_explicit((_Atomic uint32_t*)&slots()[index].owner, thread, memory_order_relaxed);
        previous->next = node;
        previous = node;
    }

    previous->next = &robust_head.list;
    robust_head.futex_offset = (long)offsetof(cfx_overlay_slot, owner) - (long)offsetof(cfx_overlay_slot, links);
    robust_head.list_op_pending = NULL;

    /* The C library registers a list of its own for every thread, for robust mutexes; the daemon
     * has none. Without the registration a layer learns of a killed daemon when its game makes a
     * new swap chain. */
    if (syscall(SYS_set_robust_list, &robust_head, sizeof(robust_head)) != 0) {
        LOG_WARN("overlay: the kernel does not mark the slots of a daemon that dies: %s", strerror(errno));
    }
}

bool cfx_overlay_open(void) {
    if (overlay.block != NULL) {
        return true;
    }

    const int fd = memfd_create("capframex-overlay", MFD_CLOEXEC | MFD_ALLOW_SEALING);

    if (fd < 0) {
        LOG_ERROR("overlay: no shared memory: %s", strerror(errno));
        return false;
    }

    void* mapped = MAP_FAILED;

    if (ftruncate(fd, CFX_OVERLAY_BLOCK_SIZE) == 0) {
        mapped = mmap(NULL, CFX_OVERLAY_BLOCK_SIZE, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
    }

    /* Opened again for reading: what the layers are handed cannot write. The seals keep its size,
     * so that no reader can be left with a mapping that ends early. */
    char path[64];
    snprintf(path, sizeof(path), "/proc/self/fd/%d", fd);

    if (mapped != MAP_FAILED && fcntl(fd, F_ADD_SEALS, CFX_BLOCK_SEALS) == 0) {
        overlay.block_fd = open(path, O_RDONLY | O_CLOEXEC);
    }

    if (overlay.block_fd < 0) {
        LOG_ERROR("overlay: no shared memory: %s", strerror(errno));

        if (mapped != MAP_FAILED) {
            munmap(mapped, CFX_OVERLAY_BLOCK_SIZE);
        }

        close(fd);
        return false;
    }

    close(fd);
    overlay.block = mapped;
    state()->magic = CFX_OVERLAY_BLOCK_MAGIC;
    state()->overlay_version = CFX_OVERLAY_PROTOCOL_VERSION;
    state()->options = default_options;
    own_slots();
    return true;
}

void cfx_overlay_close(void) {
    close_descriptor(&overlay.scene_fd);
    close_descriptor(&overlay.incoming_fd);
    close_descriptor(&overlay.block_fd);
    /* The block stays mapped: the kernel has to reach the slots when this thread ends. */
}

int cfx_overlay_block_descriptor(void) {
    return overlay.block_fd;
}

uint32_t cfx_overlay_take_slot(int32_t pid) {
    for (uint32_t index = 0; index < CFX_OVERLAY_MAX_LAYERS; index++) {
        if (overlay.pids[index] == 0) {
            overlay.pids[index] = pid;
            update_slot(index);
            return index;
        }
    }

    return CFX_OVERLAY_MAX_LAYERS;
}

void cfx_overlay_release_slot(uint32_t slot) {
    overlay.pids[slot] = 0;
    update_slot(slot);
}

const char* cfx_overlay_set_target(const uint8_t* payload, uint32_t size) {
    if (size != sizeof(cfx_overlay_target)) {
        return "a target of the wrong size";
    }

    memcpy(&overlay.target, payload, sizeof(overlay.target));
    update_slots();
    return NULL;
}

const char* cfx_overlay_set_options(const uint8_t* payload, uint32_t size) {
    cfx_overlay_options options;

    if (size != sizeof(options)) {
        return "options of the wrong size";
    }

    memcpy(&options, payload, sizeof(options));

    if (options.zoom_percent < CFX_OVERLAY_MIN_ZOOM || options.zoom_percent > CFX_OVERLAY_MAX_ZOOM
        || options.anchor > CFX_OVERLAY_ANCHOR_TOP_CENTER || options.margin_x > CFX_OVERLAY_MAX_MARGIN
        || options.margin_y > CFX_OVERLAY_MAX_MARGIN) {
        return "options outside their bounds";
    }

    begin_write();
    state()->options = options;
    end_write();
    return NULL;
}

const char* cfx_overlay_set_values(const uint8_t* payload, uint32_t size) {
    cfx_overlay_revision revision;

    if (size < sizeof(revision) || size - sizeof(revision) > CFX_OVERLAY_MAX_VALUES) {
        return "values of an impossible size";
    }

    memcpy(&revision, payload, sizeof(revision));

    begin_write();
    state()->values_size = size - (uint32_t)sizeof(revision);
    state()->values_revision = revision.revision;
    state()->written_ns = now_ns();
    memcpy(overlay.block + CFX_OVERLAY_VALUES_OFFSET, payload + sizeof(revision), size - sizeof(revision));
    end_write();
    return NULL;
}

static void publish_scene(int fd, cfx_overlay_scene_ref scene) {
    close_descriptor(&overlay.scene_fd);
    overlay.scene_fd = fd;
    overlay.scene = scene;

    begin_write();
    state()->scene_revision = scene.revision;
    state()->scene_size = scene.size;
    end_write();
}

const char* cfx_overlay_scene_begin(const uint8_t* payload, uint32_t size) {
    cfx_overlay_scene_ref scene;

    if (size != sizeof(scene)) {
        return "a scene header of the wrong size";
    }

    memcpy(&scene, payload, sizeof(scene));
    close_descriptor(&overlay.incoming_fd);

    if (scene.size == 0) {
        publish_scene(-1, (cfx_overlay_scene_ref){0});
        return NULL;
    }

    if (scene.size < sizeof(cfx_overlay_scene) || scene.size > CFX_OVERLAY_MAX_SCENE || scene.revision == 0) {
        return "a scene of an impossible size";
    }

    overlay.incoming_fd = memfd_create("capframex-overlay-scene", MFD_CLOEXEC | MFD_ALLOW_SEALING);

    if (overlay.incoming_fd < 0) {
        return strerror(errno);
    }

    overlay.incoming = scene;
    overlay.incoming_size = 0;
    return NULL;
}

const char* cfx_overlay_scene_data(const uint8_t* payload, uint32_t size) {
    if (overlay.incoming_fd < 0) {
        return "scene data without a scene";
    }

    if (size > overlay.incoming.size - overlay.incoming_size) {
        return "more scene data than announced";
    }

    while (size > 0) {
        const ssize_t written = write(overlay.incoming_fd, payload, size);

        if (written < 0) {
            if (errno == EINTR) {
                continue;
            }

            return strerror(errno);
        }

        payload += written;
        size -= (uint32_t)written;
        overlay.incoming_size += (uint32_t)written;
    }

    return NULL;
}

const char* cfx_overlay_scene_end(const uint8_t* payload, uint32_t size) {
    cfx_overlay_revision revision;

    if (size != sizeof(revision) || overlay.incoming_fd < 0) {
        return "the end of a scene that did not begin";
    }

    memcpy(&revision, payload, sizeof(revision));

    if (revision.revision != overlay.incoming.revision || overlay.incoming_size != overlay.incoming.size) {
        return "a scene shorter than announced";
    }

    /* From here on nobody can change it, the daemon included: a layer reads it inside a game. */
    if (fcntl(overlay.incoming_fd, F_ADD_SEALS, CFX_SCENE_SEALS) != 0) {
        return strerror(errno);
    }

    const int complete = overlay.incoming_fd;
    overlay.incoming_fd = -1;
    publish_scene(complete, overlay.incoming);
    return NULL;
}

void cfx_overlay_reset(void) {
    if (overlay.block == NULL) {
        return;
    }

    overlay.target = (cfx_overlay_target){0};
    update_slots();
    close_descriptor(&overlay.incoming_fd);
    publish_scene(-1, (cfx_overlay_scene_ref){0});
    begin_write();
    state()->options = default_options;
    state()->values_size = 0;
    state()->values_revision = 0;
    state()->written_ns = 0;
    end_write();
}

cfx_overlay_scene_ref cfx_overlay_current_scene(int* descriptor) {
    *descriptor = overlay.scene_fd;
    return overlay.scene;
}
