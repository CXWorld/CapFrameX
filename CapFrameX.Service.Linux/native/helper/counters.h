#ifndef CAPFRAMEX_HELPER_COUNTERS_H
#define CAPFRAMEX_HELPER_COUNTERS_H

#include <stdint.h>

/*
 * Where the counters come from. The helper itself knows one kind of counter: a perf event,
 * opened system wide on one CPU (perf_counters.c). The test build adds a source that reads made-up
 * counters from files (fake_counters.c), so the server can be tested without the capability and
 * without the hardware.
 */
typedef struct cfx_counter_source cfx_counter_source;

struct cfx_counter_source {
    /* Opens a counter of a PMU on a CPU. Returns a handle >= 0, or -errno. */
    int (*open)(cfx_counter_source* source, uint32_t pmu_type, uint64_t config, int cpu);

    /* Reads a counter's value. Returns 0, or -errno. */
    int (*read)(cfx_counter_source* source, int handle, uint64_t* value);

    void (*close)(cfx_counter_source* source, int handle);
};

/* perf_event_open(2): the real counters. */
cfx_counter_source* cfx_perf_counters(void);

#endif /* CAPFRAMEX_HELPER_COUNTERS_H */
