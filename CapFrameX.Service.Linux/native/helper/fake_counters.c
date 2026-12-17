/*
 * Made-up counters for the helper's tests (built into cfx-helper-test only, never into the helper).
 *
 * A counter is a file <root>/fake-counters/<pmu type>-<config in hex>-<cpu> holding "<base> <rate>":
 * it reads base + rate x the seconds of CLOCK_MONOTONIC, so a test knows the average the helper has
 * to hand out over any interval. A counter without a file cannot be opened; one whose file says
 * "fail" cannot be read.
 */
#define _GNU_SOURCE
#include "fake_counters.h"

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

#include "catalog.h"

#define MAX_FAKE_COUNTERS 256

typedef struct {
    cfx_counter_source source;
    const char* root;
    char paths[MAX_FAKE_COUNTERS][160];
    bool used[MAX_FAKE_COUNTERS];
} fake_source;

static fake_source fake;

static int fake_open(cfx_counter_source* source, uint32_t pmu_type, uint64_t config, int cpu) {
    (void)source;

    char path[160];
    char text[64];

    snprintf(path, sizeof(path), "/fake-counters/%u-%llx-%d", pmu_type, (unsigned long long)config, cpu);

    if (!cfx_read_text(fake.root, path, text, sizeof(text))) {
        return -ENOENT;
    }

    for (int handle = 0; handle < MAX_FAKE_COUNTERS; handle++) {
        if (!fake.used[handle]) {
            fake.used[handle] = true;
            snprintf(fake.paths[handle], sizeof(fake.paths[handle]), "%s", path);
            return handle;
        }
    }

    return -EMFILE;
}

static int fake_read(cfx_counter_source* source, int handle, uint64_t* value) {
    (void)source;

    char text[64];

    if (handle < 0 || handle >= MAX_FAKE_COUNTERS || !fake.used[handle]
        || !cfx_read_text(fake.root, fake.paths[handle], text, sizeof(text)) || strcmp(text, "fail") == 0) {
        return -EIO;
    }

    char* end;
    unsigned long long base = strtoull(text, &end, 10);
    double rate = strtod(end, NULL);
    struct timespec now;

    clock_gettime(CLOCK_MONOTONIC, &now);
    *value = base + (uint64_t)(rate * ((double)now.tv_sec + (double)now.tv_nsec / 1e9));
    return 0;
}

static void fake_close(cfx_counter_source* source, int handle) {
    (void)source;

    if (handle >= 0 && handle < MAX_FAKE_COUNTERS) {
        fake.used[handle] = false;
    }
}

cfx_counter_source* cfx_fake_counters(const char* root) {
    fake.root = root;
    fake.source.open = fake_open;
    fake.source.read = fake_read;
    fake.source.close = fake_close;
    return &fake.source;
}
