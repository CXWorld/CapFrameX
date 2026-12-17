/*
 * The counters of perf's PMUs, through perf_event_open(2).
 *
 * Every event is opened system wide (pid -1) on the one CPU its PMU names in `cpumask`: the RAPL
 * and the GPU PMUs count for a package or a device, not for a task, and refuse anything else. Such
 * an event needs CAP_PERFMON (or perf_event_paranoid below 1), which is the one capability the
 * helper's unit gives it. The event counts from its opening; the helper reads it and divides
 * differences, and never resets, samples or maps it.
 */
#define _GNU_SOURCE
#include "counters.h"

#include <errno.h>
#include <linux/perf_event.h>
#include <string.h>
#include <sys/syscall.h>
#include <unistd.h>

static int perf_open(cfx_counter_source* source, uint32_t pmu_type, uint64_t config, int cpu) {
    (void)source;

    struct perf_event_attr attr;
    memset(&attr, 0, sizeof(attr));
    attr.size = sizeof(attr);
    attr.type = pmu_type;
    attr.config = config;

    long fd = syscall(SYS_perf_event_open, &attr, -1, cpu, -1, PERF_FLAG_FD_CLOEXEC);
    return fd < 0 ? -errno : (int)fd;
}

static int perf_read(cfx_counter_source* source, int handle, uint64_t* value) {
    (void)source;

    ssize_t got = read(handle, value, sizeof(*value));

    if (got == (ssize_t)sizeof(*value)) {
        return 0;
    }

    return got < 0 ? -errno : -EIO;
}

static void perf_close(cfx_counter_source* source, int handle) {
    (void)source;
    close(handle);
}

static cfx_counter_source perf_source = {
    .open = perf_open,
    .read = perf_read,
    .close = perf_close,
};

cfx_counter_source* cfx_perf_counters(void) {
    return &perf_source;
}
