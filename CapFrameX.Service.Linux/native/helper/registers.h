#ifndef CAPFRAMEX_HELPER_REGISTERS_H
#define CAPFRAMEX_HELPER_REGISTERS_H

#include <stdbool.h>
#include <stdint.h>

#include "catalog.h"

/*
 * Model-specific registers, read-only (stage 2 of the helper, the low-level unit). A register of a
 * logical CPU is read through /dev/cpu/N/msr opened O_RDONLY: the kernel's msr driver reads the
 * register at the file offset on that CPU (arch/x86/kernel/msr.c), which takes CAP_SYS_RAWIO, and
 * the device is root's, which takes CAP_DAC_READ_SEARCH. Nothing here can write: the device is
 * never opened for writing, there is no write call in this file, and the helper's filter refuses
 * an open for writing and the WRMSR ioctl alike.
 */
typedef struct cfx_register_source cfx_register_source;

struct cfx_register_source {
    /* Opens the registers of a logical CPU. Returns a handle >= 0, or -errno. */
    int (*open)(cfx_register_source* source, int cpu);

    /* Reads a register. Returns 0, or -errno. */
    int (*read)(cfx_register_source* source, int handle, uint32_t msr, uint64_t* value);

    void (*close)(cfx_register_source* source, int handle);

    /* The time stamp counter now. */
    uint64_t (*timestamp_counter)(cfx_register_source* source);
};

/* /dev/cpu/N/msr and the processor's own time stamp counter. */
cfx_register_source* cfx_msr_registers(void);

/* What CPUID says about the processor: vendor and the family and model as Linux counts them. */
typedef struct {
    char vendor[13];
    uint32_t family;
    uint32_t model;
} cfx_cpu_identity;

cfx_cpu_identity cfx_cpuid(void);

/*
 * Adds the register values the table has for this processor. Intel: per package the core voltage,
 * the bus clock, the ring clock (from the kernel's file, which only root may read) and the
 * performance limit reasons on the models that have their layout; per core its VID. AMD, from Zen
 * on: per core its VID. Only sysfs below root is read - which CPUs are online, which package and
 * core they belong to - and nothing is opened.
 */
void cfx_catalog_add_registers(cfx_catalog* catalog, const char* root, cfx_cpu_identity identity);

/* Whether MSR_CORE_PERF_LIMIT_REASONS has the layout of the 6th generation Core: the models the
 * Windows reader (IntelPerfLimitReasons.IsSupported) lists. */
bool cfx_has_limit_reasons(cfx_cpu_identity identity);

/* The interface between an AMD processor and its voltage regulator, which gives a VID its meaning. */
typedef enum {
    CFX_VID_UNKNOWN = 0,
    CFX_VID_SVI2 = 2, /* 1.55 V - 6.25 mV x VID */
    CFX_VID_SVI3 = 3, /* 0.245 V + 5 mV x VID */
} cfx_vid_interface;

/* By family and model, as the Windows reader (AmdCoreVid) has it. Unknown for a processor nobody
 * has a source for, Zen 6 above all: it gets no value instead of one that may be wrong. */
cfx_vid_interface cfx_amd_vid_interface(cfx_cpu_identity identity);

#endif /* CAPFRAMEX_HELPER_REGISTERS_H */
