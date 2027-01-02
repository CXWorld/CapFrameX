/*
 * The register table of the low-level helper: which registers it reads on which processor, and
 * what it hands out from each - never a register, only the value decoded from it.
 *
 * Intel, family 6 and 18 (Nova Lake), the values the Windows reader (IntelCpu) takes from them:
 *
 *   IA32_PERF_STATUS (0x198)         bits 47:32 / 8192 V: "CPU Core" (first CPU of the package)
 *                                    and each core's VID (first thread of the core)
 *   MSR_PLATFORM_INFO (0xCE)         bits 15:8, the maximum non-turbo ratio: the time stamp
 *                                    counter's frequency over it is "Bus Speed"
 *   MSR_CORE_PERF_LIMIT_REASONS      the eleven status bits of IntelPerfLimitReasons, on the
 *   (0x64F)                          models it lists; the log bits stay set until written, so
 *                                    they are not read
 *   intel_uncore_frequency/package_NN_die_00/current_freq_khz  "Uncore Ring Clock", the kernel's
 *                                    file (mode 0400 root) instead of MSR 0x621
 *
 * AMD, families 17h, 19h and 1Ah (Zen to Zen 5), the value the Windows reader (Amd17Cpu) takes:
 *
 *   HwPstateStatus (0xC0010293)      bits 21:14, CurCpuVid: the voltage each core asks for (first
 *                                    thread of the core), in the code of SVI2 or SVI3
 *
 * The rest of stage 3 (core energy, the SMU's table) is not here yet.
 */
#define _GNU_SOURCE
#include "registers.h"

#include <cpuid.h>
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <x86intrin.h>

#include "log.h"

#define IA32_PERF_STATUS 0x198u
#define MSR_PLATFORM_INFO 0xCEu
#define MSR_CORE_PERF_LIMIT_REASONS 0x64Fu
#define MSR_AMD_HW_PSTATE_STATUS 0xC0010293u
#define MAX_CPUS 1024

static int msr_open(cfx_register_source* source, int cpu) {
    (void)source;

    char path[64];
    snprintf(path, sizeof(path), "/dev/cpu/%d/msr", cpu);

    /* Read-only, and nothing else: the msr driver checks CAP_SYS_RAWIO when it is opened. */
    int fd = open(path, O_RDONLY | O_CLOEXEC);
    return fd < 0 ? -errno : fd;
}

static int msr_read(cfx_register_source* source, int handle, uint32_t msr, uint64_t* value) {
    (void)source;

    ssize_t got = pread(handle, value, sizeof(*value), (off_t)msr);

    if (got == (ssize_t)sizeof(*value)) {
        return 0;
    }

    /* EIO: the register does not exist on this CPU (the read faulted). */
    return got < 0 ? -errno : -EIO;
}

static void msr_close(cfx_register_source* source, int handle) {
    (void)source;
    close(handle);
}

static uint64_t msr_timestamp_counter(cfx_register_source* source) {
    (void)source;
    return __rdtsc();
}

static cfx_register_source msr_source = {
    .open = msr_open,
    .read = msr_read,
    .close = msr_close,
    .timestamp_counter = msr_timestamp_counter,
};

cfx_register_source* cfx_msr_registers(void) {
    return &msr_source;
}

cfx_cpu_identity cfx_cpuid(void) {
    cfx_cpu_identity identity = {.vendor = "", .family = 0, .model = 0};
    unsigned int eax, ebx, ecx, edx;

    if (__get_cpuid(0, &eax, &ebx, &ecx, &edx)) {
        memcpy(identity.vendor, &ebx, 4);
        memcpy(identity.vendor + 4, &edx, 4);
        memcpy(identity.vendor + 8, &ecx, 4);
        identity.vendor[12] = '\0';
    }

    if (__get_cpuid(1, &eax, &ebx, &ecx, &edx)) {
        uint32_t family = (eax >> 8) & 0xF;
        uint32_t model = (eax >> 4) & 0xF;

        /* As the kernel counts them (arch/x86/lib/cpu.c): the extended family from 0xF on, the
           extended model from family 6 on. */
        if (family == 0xF) {
            family += (eax >> 20) & 0xFF;
        }

        if (family >= 6) {
            model |= ((eax >> 16) & 0xF) << 4;
        }

        identity.family = family;
        identity.model = model;
    }

    return identity;
}

bool cfx_has_limit_reasons(cfx_cpu_identity identity) {
    if (strcmp(identity.vendor, "GenuineIntel") != 0) {
        return false;
    }

    if (identity.family == 0x12) {
        return true; /* Nova Lake: every model of family 18, as the Windows reader takes it */
    }

    if (identity.family != 6) {
        return false;
    }

    switch (identity.model) {
        case 0x4E: case 0x5E:             /* Skylake (not Skylake-X 0x55) */
        case 0x8E: case 0x9E:             /* Kaby Lake, Coffee Lake */
        case 0x66:                        /* Cannon Lake */
        case 0x7D: case 0x7E:             /* Ice Lake client */
        case 0xA5: case 0xA6:             /* Comet Lake */
        case 0x8C: case 0x8D:             /* Tiger Lake */
        case 0xA7:                        /* Rocket Lake */
        case 0x97: case 0x9A:             /* Alder Lake (not Alder Lake-N 0xBE) */
        case 0xB7: case 0xBA:             /* Raptor Lake (not Raptor Lake-N 0xBF) */
        case 0xD7:                        /* Bartlett Lake */
        case 0xAA: case 0xAC:             /* Meteor Lake */
        case 0xB5: case 0xC5: case 0xC6:  /* Arrow Lake */
        case 0xBD:                        /* Lunar Lake */
        case 0xCC:                        /* Panther Lake */
        case 0xD5:                        /* Wildcat Lake */
            return true;
        default:
            return false;
    }
}

cfx_vid_interface cfx_amd_vid_interface(cfx_cpu_identity identity) {
    if (strcmp(identity.vendor, "AuthenticAMD") != 0) {
        return CFX_VID_UNKNOWN;
    }

    /* The models come in blocks of 16, one or two products each. */
    switch (identity.family << 8 | (identity.model & 0xF0)) {
        case 0x1700: case 0x1710: case 0x1720: /* Zen, Zen+ */
        case 0x1730:                           /* Zen 2: Rome, Threadripper 3000 */
        case 0x1750:                           /* Zen: Fire Flight */
        case 0x1760: case 0x1770:              /* Zen 2: Renoir, Lucienne, Matisse */
        case 0x1790:                           /* Zen 2: Van Gogh */
        case 0x1900:                           /* Zen 3: Milan, Threadripper 5000 */
        case 0x1920:                           /* Zen 3: Vermeer */
        case 0x1950:                           /* Zen 3: Cezanne */
            return CFX_VID_SVI2;

        case 0x17A0:                           /* Zen 2: Mendocino */
        case 0x1940:                           /* Zen 3+: Rembrandt */
        case 0x1910:                           /* Zen 4: Genoa, Threadripper 7000 */
        case 0x1960: case 0x1970:              /* Zen 4: Raphael, Phoenix, Hawk Point */
        case 0x19A0:                           /* Zen 4c: Bergamo */
        case 0x1A00: case 0x1A10: case 0x1A20: /* Zen 5: Turin, Threadripper 9000, Strix Point */
        case 0x1A40:                           /* Zen 5: Granite Ridge */
        case 0x1A60: case 0x1A70:              /* Zen 5: Krackan Point, Strix Halo */
            return CFX_VID_SVI3;

        default:
            return CFX_VID_UNKNOWN;
    }
}

/* The status bits of MSR_CORE_PERF_LIMIT_REASONS in the order of the Windows reader's sensors. */
static const struct {
    uint32_t bit;
    const char* name;
} limit_reasons[] = {
    {0, "limit-prochot"},
    {1, "limit-thermal"},
    {4, "limit-residency-state"},
    {5, "limit-average-thermal"},
    {6, "limit-vr-thermal"},
    {7, "limit-vr-current"},
    {8, "limit-electrical"},
    {10, "limit-pl1"},
    {11, "limit-pl2"},
    {12, "limit-max-turbo"},
    {13, "limit-turbo-attenuation"},
};

typedef struct {
    int cpu;
    int package;
    int core;
} logical_cpu;

static int compare_cpus(const void* left, const void* right) {
    const logical_cpu* a = left;
    const logical_cpu* b = right;

    if (a->package != b->package) {
        return a->package - b->package;
    }

    if (a->core != b->core) {
        return a->core - b->core;
    }

    return a->cpu - b->cpu;
}

/* The online CPUs with their package and core, from sysfs; sorted by package, core and number. */
static size_t read_cpus(const char* root, logical_cpu* cpus, size_t capacity) {
    char path[512];
    snprintf(path, sizeof(path), "%s/sys/devices/system/cpu", root);

    DIR* directory = opendir(path);

    if (directory == NULL) {
        return 0;
    }

    size_t count = 0;

    for (struct dirent* entry = readdir(directory); entry != NULL && count < capacity; entry = readdir(directory)) {
        char* end;
        long number;

        if (strncmp(entry->d_name, "cpu", 3) != 0 || entry->d_name[3] < '0' || entry->d_name[3] > '9'
            || (number = strtol(entry->d_name + 3, &end, 10)) < 0 || *end != '\0' || number >= MAX_CPUS) {
            continue;
        }

        char file[160];
        char text[32];

        /* An offline CPU has no topology directory. */
        snprintf(file, sizeof(file), "/sys/devices/system/cpu/cpu%ld/topology/core_id", number);

        if (!cfx_read_text(root, file, text, sizeof(text))) {
            continue;
        }

        int core = atoi(text);
        snprintf(file, sizeof(file), "/sys/devices/system/cpu/cpu%ld/topology/physical_package_id", number);
        int package = cfx_read_text(root, file, text, sizeof(text)) ? atoi(text) : 0;

        cpus[count++] = (logical_cpu){.cpu = (int)number, .package = package < 0 ? 0 : package, .core = core};
    }

    closedir(directory);
    qsort(cpus, count, sizeof(cpus[0]), compare_cpus);
    return count;
}

static cfx_value* add_register(cfx_catalog* catalog, uint32_t kind, uint32_t source, int package, int cpu,
                               const char* name, cfx_method method) {
    cfx_value* value = cfx_catalog_add_value(catalog, kind, source, package, "", name);

    if (value != NULL) {
        value->method = method;
        value->info.interval_ms = CFX_HELPER_REGISTER_INTERVAL_MS;
        value->register_cpu = cpu;
    }

    return value;
}

/* The voltage each core asks for, read on its first thread. */
static void add_amd_vids(cfx_catalog* catalog, const char* root, cfx_vid_interface interface) {
    static logical_cpu cpus[MAX_CPUS];
    size_t count = read_cpus(root, cpus, MAX_CPUS);

    for (size_t i = 0; i < count; i++) {
        if (i > 0 && cpus[i].package == cpus[i - 1].package && cpus[i].core == cpus[i - 1].core) {
            continue;
        }

        cfx_value* value = add_register(catalog, CFX_HELPER_KIND_VOLTAGE, CFX_HELPER_SOURCE_REGISTER, cpus[i].package,
                                        cpus[i].cpu, "core-vid", CFX_METHOD_REGISTER_FIELD);

        if (value != NULL) {
            value->info.cpu = cpus[i].cpu;
            value->msr = MSR_AMD_HW_PSTATE_STATUS;
            value->low_bit = 14;
            value->high_bit = 21;
            value->scale = interface == CFX_VID_SVI3 ? 5.0 : -6.25; /* mV per step */
            value->offset = interface == CFX_VID_SVI3 ? 245.0 : 1550.0;
        }
    }
}

void cfx_catalog_add_registers(cfx_catalog* catalog, const char* root, cfx_cpu_identity identity) {
    catalog->access |= CFX_HELPER_ACCESS_REGISTERS;

    cfx_vid_interface interface = cfx_amd_vid_interface(identity);

    if (interface != CFX_VID_UNKNOWN) {
        add_amd_vids(catalog, root, interface);
        LOG_DEBUG("catalogue: %u register values for %s family %#x model %#x", catalog->count, identity.vendor,
                  identity.family, identity.model);
        return;
    }

    if (strcmp(identity.vendor, "GenuineIntel") != 0 || (identity.family != 6 && identity.family != 0x12)) {
        LOG_INFO("no register table for %s family %#x model %#x", identity.vendor, identity.family, identity.model);
        return;
    }

    static logical_cpu cpus[MAX_CPUS];
    size_t count = read_cpus(root, cpus, MAX_CPUS);
    bool limits = cfx_has_limit_reasons(identity);

    for (size_t i = 0; i < count; i++) {
        bool first_of_package = i == 0 || cpus[i].package != cpus[i - 1].package;
        bool first_of_core = first_of_package || cpus[i].core != cpus[i - 1].core;
        int package = cpus[i].package;
        int cpu = cpus[i].cpu;
        cfx_value* value;

        if (first_of_package) {
            /* The package's values, read on its first CPU; the catalogue names no CPU for them. */
            if ((value = add_register(catalog, CFX_HELPER_KIND_VOLTAGE, CFX_HELPER_SOURCE_REGISTER, package, cpu,
                                      "core-voltage", CFX_METHOD_REGISTER_FIELD)) != NULL) {
                value->msr = IA32_PERF_STATUS;
                value->low_bit = 32;
                value->high_bit = 47;
                value->scale = 1000.0 / 8192.0; /* mV per unit of the VID */
            }

            if ((value = add_register(catalog, CFX_HELPER_KIND_FREQUENCY, CFX_HELPER_SOURCE_REGISTER, package, cpu,
                                      "bus-clock", CFX_METHOD_BUS_CLOCK)) != NULL) {
                value->msr = MSR_PLATFORM_INFO;
                value->low_bit = 8;
                value->high_bit = 15;
            }

            char file[96];
            char listing[512];

            snprintf(file, sizeof(file), "/sys/devices/system/cpu/intel_uncore_frequency/package_%02d_die_00", package);

            /* The directory is everybody's to see; its current_freq_khz is root's to read. */
            snprintf(listing, sizeof(listing), "%s%s", root, file);
            DIR* uncore = opendir(listing);

            if (uncore != NULL) {
                closedir(uncore);

                if ((value = add_register(catalog, CFX_HELPER_KIND_FREQUENCY, CFX_HELPER_SOURCE_KERNEL, package, cpu,
                                          "uncore-clock", CFX_METHOD_KERNEL_FILE)) != NULL) {
                    snprintf(value->path, sizeof(value->path), "%s/current_freq_khz", file);
                    value->scale = 0.001; /* MHz per kHz */
                }
            }

            for (size_t r = 0; limits && r < sizeof(limit_reasons) / sizeof(limit_reasons[0]); r++) {
                if ((value = add_register(catalog, CFX_HELPER_KIND_FLAG, CFX_HELPER_SOURCE_REGISTER, package, cpu,
                                          limit_reasons[r].name, CFX_METHOD_REGISTER_BIT)) != NULL) {
                    value->msr = MSR_CORE_PERF_LIMIT_REASONS;
                    value->low_bit = value->high_bit = limit_reasons[r].bit;
                }
            }
        }

        if (first_of_core
            && (value = add_register(catalog, CFX_HELPER_KIND_VOLTAGE, CFX_HELPER_SOURCE_REGISTER, package, cpu,
                                     "core-vid", CFX_METHOD_REGISTER_FIELD)) != NULL) {
            value->info.cpu = cpu;
            value->msr = IA32_PERF_STATUS;
            value->low_bit = 32;
            value->high_bit = 47;
            value->scale = 1000.0 / 8192.0;
        }
    }

    LOG_DEBUG("catalogue: %u register values for %s family %#x model %#x", catalog->count, identity.vendor,
              identity.family, identity.model);
}
