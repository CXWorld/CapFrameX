#ifndef CAPFRAMEX_HELPER_CATALOG_H
#define CAPFRAMEX_HELPER_CATALOG_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#include "capframex_helper_protocol.h"

/* The most values a helper offers. */
#define CFX_CATALOG_MAX_VALUES 1024u

typedef enum {
    /* One counter: its difference over the interval, times scale per second. */
    CFX_METHOD_RATE = 1,
    /* Two counters that run together: the first's difference over the second's (xe's busy ticks). */
    CFX_METHOD_RATIO = 2,
    /* Bits low..high of a register of one CPU, times scale plus offset: a VID. 0 reads as no value. */
    CFX_METHOD_REGISTER_FIELD = 3,
    /* Bit low of a register of one CPU: a flag. */
    CFX_METHOD_REGISTER_BIT = 4,
    /* The time stamp counter's frequency over the ratio in bits low..high of a register. */
    CFX_METHOD_BUS_CLOCK = 5,
    /* A number in a file below root, times scale: the kernel's files that only root may read. */
    CFX_METHOD_KERNEL_FILE = 6,
} cfx_method;

/* A perf event: a PMU's type, the event's config, and the CPU it is opened on. */
typedef struct {
    uint32_t pmu_type;
    uint64_t config;
    int cpu;
} cfx_counter_spec;

/* A value the helper can read, and how. info.id is its index in the catalogue. */
typedef struct {
    cfx_helper_value_info info;
    cfx_method method;
    cfx_counter_spec counters[2];
    double scale; /* RATE: units of the kind for one count per second; FIELD, FILE: per unit read */
    double offset; /* FIELD: added to it, in units of the kind */
    int register_cpu;  /* REGISTER_*, BUS_CLOCK: the logical CPU the register is read on */
    uint32_t msr;
    uint32_t low_bit;
    uint32_t high_bit;
    char path[160];    /* KERNEL_FILE */
} cfx_value;

typedef struct {
    cfx_value* values;
    uint32_t count;
    uint32_t capacity;
    uint32_t access; /* CFX_HELPER_ACCESS_* */
} cfx_catalog;

/*
 * Finds the perf counters this machine has: the RAPL domains of perf's "power" PMU and the busy
 * times, frequency and RC6 residency of the Intel GPUs' PMUs (i915, and xe where its PMU has the
 * events). Only the sysfs files below `root` are read ("" on a real machine); nothing is opened.
 */
void cfx_catalog_add_perf(cfx_catalog* catalog, const char* root);

/* Adds a value with the next id; NULL when the catalogue is full. */
cfx_value* cfx_catalog_add_value(cfx_catalog* catalog, uint32_t kind, uint32_t source, int package, const char* device,
                                 const char* name);

void cfx_catalog_free(cfx_catalog* catalog);

/* Reads a small text file below root into buffer, without its line break. False when it cannot. */
bool cfx_read_text(const char* root, const char* path, char* buffer, size_t size);

#endif /* CAPFRAMEX_HELPER_CATALOG_H */
