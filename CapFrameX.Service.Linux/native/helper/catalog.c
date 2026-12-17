/*
 * What the helper offers on this machine, found from sysfs alone.
 *
 * perf describes each PMU under /sys/bus/event_source/devices/<pmu>: its `type` (the number
 * perf_event_open takes), the CPUs it counts on (`cpumask`: one per package for RAPL, one for a
 * GPU), its named events (`events/<name>` holds the config, as "event=0x02" or
 * "config=0x100000", beside `<name>.unit` and `<name>.scale`) and how the terms of an event map
 * to the bits of the config (`format/<term>`, "config:0-7"). Documentation/ABI/testing/
 * sysfs-bus-event_source-devices-events and -format.
 *
 * Only the PMUs named here are looked at - "power", "i915", "i915_<pci address>",
 * "xe_<pci address>" - and nothing of any other device, a graphics card of another vendor least of
 * all, is read or opened.
 */
#define _GNU_SOURCE
#include "catalog.h"

#include <ctype.h>
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#include "log.h"

#define EVENT_SOURCES "/sys/bus/event_source/devices"
#define MAX_CPUS_PER_PMU 64

bool cfx_read_text(const char* root, const char* path, char* buffer, size_t size) {
    char full[1024];

    if (size == 0 || snprintf(full, sizeof(full), "%s%s", root, path) >= (int)sizeof(full)) {
        return false;
    }

    int fd = open(full, O_RDONLY | O_CLOEXEC);

    if (fd < 0) {
        return false;
    }

    ssize_t got = read(fd, buffer, size - 1);
    close(fd);

    if (got < 0) {
        return false;
    }

    buffer[got] = '\0';

    while (got > 0 && (buffer[got - 1] == '\n' || buffer[got - 1] == ' ')) {
        buffer[--got] = '\0';
    }

    return true;
}

static bool read_number(const char* root, const char* path, long long* value) {
    char text[64];
    char* end;

    if (!cfx_read_text(root, path, text, sizeof(text)) || text[0] == '\0') {
        return false;
    }

    errno = 0;
    *value = strtoll(text, &end, 0);
    return errno == 0 && end != text && *end == '\0';
}

/* "0", "0,28", "0-1": the CPUs of a PMU's cpumask. */
static int parse_cpu_list(const char* text, int* cpus, int capacity) {
    int count = 0;
    const char* at = text;

    while (*at != '\0' && count < capacity) {
        char* end;
        long first = strtol(at, &end, 10);

        if (end == at || first < 0) {
            break;
        }

        long last = first;
        at = end;

        if (*at == '-') {
            last = strtol(at + 1, &end, 10);

            if (end == at + 1 || last < first) {
                break;
            }

            at = end;
        }

        for (long cpu = first; cpu <= last && count < capacity; cpu++) {
            cpus[count++] = (int)cpu;
        }

        if (*at == ',') {
            at++;
        } else {
            break;
        }
    }

    return count;
}

static int pmu_cpus(const char* root, const char* pmu, int* cpus, int capacity) {
    char path[256];
    char text[512];

    snprintf(path, sizeof(path), EVENT_SOURCES "/%s/cpumask", pmu);

    return cfx_read_text(root, path, text, sizeof(text)) ? parse_cpu_list(text, cpus, capacity) : 0;
}

/* Puts a term's value into the config bits its format names: "config:60-63", "config:12". */
static bool apply_term(const char* root, const char* pmu, const char* term, uint64_t value, uint64_t* config) {
    if (strcmp(term, "config") == 0) {
        *config = value;
        return true;
    }

    char path[256];
    char format[64];

    if (snprintf(path, sizeof(path), EVENT_SOURCES "/%s/format/%s", pmu, term) >= (int)sizeof(path)
        || !cfx_read_text(root, path, format, sizeof(format)) || strncmp(format, "config:", 7) != 0) {
        /* config1, config2 and bit lists of several ranges are not needed for these PMUs. */
        return false;
    }

    char* end;
    unsigned long low = strtoul(format + 7, &end, 10);
    unsigned long high = low;

    if (*end == '-') {
        high = strtoul(end + 1, &end, 10);
    }

    if (*end != '\0' || high < low || high > 63) {
        return false;
    }

    unsigned long width = high - low + 1;
    uint64_t mask = width >= 64 ? UINT64_MAX : ((1ull << width) - 1);

    if ((value & ~mask) != 0) {
        return false;
    }

    *config |= value << low;
    return true;
}

typedef struct {
    const char* term;
    uint64_t value;
} term_value;

/* The config of a named event, with terms added to the ones its file names. */
static bool event_config(const char* root, const char* pmu, const char* event, const term_value* extra,
                         size_t extra_count, uint64_t* config) {
    char path[256];
    char text[256];

    if (snprintf(path, sizeof(path), EVENT_SOURCES "/%s/events/%s", pmu, event) >= (int)sizeof(path)
        || !cfx_read_text(root, path, text, sizeof(text))) {
        return false;
    }

    *config = 0;

    for (char* save = NULL, *pair = strtok_r(text, ",", &save); pair != NULL; pair = strtok_r(NULL, ",", &save)) {
        char* equals = strchr(pair, '=');
        uint64_t value = 1;

        if (equals != NULL) {
            *equals = '\0';
            char* end;
            errno = 0;
            value = strtoull(equals + 1, &end, 0);

            if (errno != 0 || *end != '\0') {
                return false;
            }
        }

        if (!apply_term(root, pmu, pair, value, config)) {
            return false;
        }
    }

    for (size_t i = 0; i < extra_count; i++) {
        if (!apply_term(root, pmu, extra[i].term, extra[i].value, config)) {
            return false;
        }
    }

    return true;
}

static bool event_text(const char* root, const char* pmu, const char* event, const char* suffix, char* text,
                       size_t size) {
    char path[256];

    return snprintf(path, sizeof(path), EVENT_SOURCES "/%s/events/%s%s", pmu, event, suffix) < (int)sizeof(path)
           && cfx_read_text(root, path, text, size);
}

cfx_value* cfx_catalog_add_value(cfx_catalog* catalog, uint32_t kind, uint32_t source, int package, const char* device,
                            const char* name) {
    if (catalog->count >= CFX_CATALOG_MAX_VALUES) {
        return NULL;
    }

    if (catalog->count == catalog->capacity) {
        uint32_t capacity = catalog->capacity > 0 ? catalog->capacity * 2 : 32;
        cfx_value* grown = realloc(catalog->values, capacity * sizeof(cfx_value));

        if (grown == NULL) {
            return NULL;
        }

        catalog->values = grown;
        catalog->capacity = capacity;
    }

    cfx_value* value = &catalog->values[catalog->count];
    memset(value, 0, sizeof(*value));
    value->info.id = catalog->count;
    value->info.kind = kind;
    value->info.source = source;
    value->info.package = package;
    value->info.cpu = -1;
    value->info.interval_ms = CFX_HELPER_MIN_INTERVAL_MS;
    snprintf(value->info.device, sizeof(value->info.device), "%s", device);
    snprintf(value->info.name, sizeof(value->info.name), "%s", name);
    catalog->count++;
    return value;
}

/*
 * RAPL through perf: energy-pkg, -cores, -gpu, -ram, -psys, in joules times their scale
 * (arch/x86/events/rapl.c). The PMU counts per package and lists one CPU of each in its cpumask;
 * the kernel extends the 32-bit registers to 64 bits itself, so a counter does not wrap.
 */
static void add_rapl(cfx_catalog* catalog, const char* root) {
    static const char* const events[] = {"energy-pkg", "energy-cores", "energy-gpu", "energy-ram", "energy-psys"};
    long long type;
    int cpus[MAX_CPUS_PER_PMU];

    if (!read_number(root, EVENT_SOURCES "/power/type", &type)) {
        return;
    }

    int cpu_count = pmu_cpus(root, "power", cpus, MAX_CPUS_PER_PMU);

    for (size_t e = 0; e < sizeof(events) / sizeof(events[0]); e++) {
        uint64_t config;
        char text[64];

        if (!event_config(root, "power", events[e], NULL, 0, &config)
            || !event_text(root, "power", events[e], ".scale", text, sizeof(text))) {
            continue;
        }

        char* end;
        double joules = strtod(text, &end);

        if (end == text || !(joules > 0)) {
            continue;
        }

        /* The platform's domain is one for the machine: the first package's CPU reads it. */
        int count = strcmp(events[e], "energy-psys") == 0 && cpu_count > 1 ? 1 : cpu_count;

        for (int c = 0; c < count; c++) {
            char path[128];
            long long package = 0;

            snprintf(path, sizeof(path), "/sys/devices/system/cpu/cpu%d/topology/physical_package_id", cpus[c]);

            if (!read_number(root, path, &package) || package < 0) {
                package = 0;
            }

            cfx_value* value = cfx_catalog_add_value(catalog, CFX_HELPER_KIND_POWER, CFX_HELPER_SOURCE_RAPL, (int)package, "",
                                         events[e]);

            if (value == NULL) {
                return;
            }

            value->method = CFX_METHOD_RATE;
            value->counters[0] = (cfx_counter_spec){(uint32_t)type, config, cpus[c]};
            value->scale = joules * 100.0; /* joules per second in 0.01 W */
        }
    }
}

static bool is_pci_address(const char* name) {
    /* dddd:bb:dd.f */
    if (strlen(name) != 12 || name[4] != ':' || name[7] != ':' || name[10] != '.') {
        return false;
    }

    for (int i = 0; i < 12; i++) {
        if (i != 4 && i != 7 && i != 10 && !isxdigit((unsigned char)name[i])) {
            return false;
        }
    }

    return true;
}

/* "i915_0000_03_00.0" -> "0000:03:00.0"; the plain "i915" is the integrated GPU's. */
static bool pmu_device(const char* root, const char* pmu, const char* prefix, char* address, size_t size) {
    size_t length = strlen(prefix);

    if (pmu[length] == '_') {
        snprintf(address, size, "%s", pmu + length + 1);

        for (char* at = address; *at != '\0'; at++) {
            if (*at == '_') {
                *at = ':';
            }
        }

        return is_pci_address(address);
    }

    /* The integrated GPU registers its PMU without an address; it is the device of the driver on
       the root bus (always 0000:00:02.0 on Intel's processors). */
    char path[256];
    snprintf(path, sizeof(path), "%s/sys/bus/pci/drivers/%s", root, prefix);

    DIR* directory = opendir(path);

    if (directory == NULL) {
        return false;
    }

    bool found = false;

    for (struct dirent* entry = readdir(directory); entry != NULL && !found; entry = readdir(directory)) {
        if (is_pci_address(entry->d_name) && strncmp(entry->d_name + 5, "00:", 3) == 0) {
            /* An address is twelve characters (is_pci_address). */
            snprintf(address, size, "%.12s", entry->d_name);
            found = true;
        }
    }

    closedir(directory);
    return found;
}

static bool has_suffix(const char* text, const char* suffix) {
    size_t length = strlen(text);
    size_t tail = strlen(suffix);

    return length > tail && strcmp(text + length - tail, suffix) == 0;
}

static int compare_names(const void* left, const void* right) {
    return strcmp(*(const char* const*)left, *(const char* const*)right);
}

/*
 * i915's PMU (drivers/gpu/drm/i915/i915_pmu.c): "<engine>-busy" in nanoseconds per engine
 * (rcs0, bcs0, vcs0, vecs0, ccs0, ...), "actual-frequency" in MHz times seconds and
 * "rc6-residency" in nanoseconds - with "-gt<N>" behind the last two where the device has
 * several GTs.
 */
static void add_i915(cfx_catalog* catalog, const char* root, const char* pmu) {
    char device[32];
    long long type;
    int cpus[MAX_CPUS_PER_PMU];
    char path[256];

    snprintf(path, sizeof(path), EVENT_SOURCES "/%s/type", pmu);

    if (!pmu_device(root, pmu, "i915", device, sizeof(device)) || !read_number(root, path, &type)
        || pmu_cpus(root, pmu, cpus, MAX_CPUS_PER_PMU) < 1) {
        return;
    }

    char directory_path[512];
    snprintf(directory_path, sizeof(directory_path), "%s" EVENT_SOURCES "/%s/events", root, pmu);

    DIR* directory = opendir(directory_path);

    if (directory == NULL) {
        return;
    }

    char* names[256];
    size_t name_count = 0;

    for (struct dirent* entry = readdir(directory); entry != NULL && name_count < 256; entry = readdir(directory)) {
        const char* name = entry->d_name;

        if (strchr(name, '.') != NULL) {
            continue;
        }

        if (has_suffix(name, "-busy") || strncmp(name, "actual-frequency", 16) == 0
            || strncmp(name, "rc6-residency", 13) == 0) {
            names[name_count] = strdup(name);

            if (names[name_count] != NULL) {
                name_count++;
            }
        }
    }

    closedir(directory);

    /* The order of a directory is not promised; the catalogue's is. */
    qsort(names, name_count, sizeof(names[0]), compare_names);

    for (size_t i = 0; i < name_count; i++) {
        uint64_t config;
        char unit[32] = "";

        event_text(root, pmu, names[i], ".unit", unit, sizeof(unit));

        bool busy = has_suffix(names[i], "-busy") || strncmp(names[i], "rc6-residency", 13) == 0;
        uint32_t kind = busy ? CFX_HELPER_KIND_SHARE : CFX_HELPER_KIND_FREQUENCY;
        bool known_unit = busy ? strcmp(unit, "ns") == 0 : strcmp(unit, "M") == 0;

        if (known_unit && event_config(root, pmu, names[i], NULL, 0, &config)) {
            cfx_value* value = cfx_catalog_add_value(catalog, kind, CFX_HELPER_SOURCE_I915, -1, device, names[i]);

            if (value != NULL) {
                value->method = CFX_METHOD_RATE;
                value->counters[0] = (cfx_counter_spec){(uint32_t)type, config, cpus[0]};
                /* Nanoseconds per second in 0.1 %; MHz times seconds per second in MHz. */
                value->scale = busy ? 1e-6 : 1.0;
            }
        }

        free(names[i]);
    }
}

/*
 * xe's PMU (drivers/gpu/drm/xe/xe_pmu.c, kernel 6.14 and later): events take the GT, the engine
 * class and the engine instance as terms; an engine's load is "engine-active-ticks" over
 * "engine-total-ticks", the GT's C6 residency "gt-c6-residency" in milliseconds. Written from the
 * kernel's documentation; no machine with xe was at hand. Only GT 0 and the first engine of each
 * class are offered; an engine the device does not have fails to open and reads unavailable.
 */
static void add_xe(cfx_catalog* catalog, const char* root, const char* pmu) {
    static const struct {
        uint64_t engine_class; /* DRM_XE_ENGINE_CLASS_* */
        const char* name;
    } engines[] = {{0, "rcs0-busy"}, {1, "bcs0-busy"}, {2, "vcs0-busy"}, {3, "vecs0-busy"}, {4, "ccs0-busy"}};

    char device[32];
    long long type;
    int cpus[MAX_CPUS_PER_PMU];
    char path[256];

    snprintf(path, sizeof(path), EVENT_SOURCES "/%s/type", pmu);

    if (!pmu_device(root, pmu, "xe", device, sizeof(device)) || !read_number(root, path, &type)
        || pmu_cpus(root, pmu, cpus, MAX_CPUS_PER_PMU) < 1) {
        return;
    }

    for (size_t e = 0; e < sizeof(engines) / sizeof(engines[0]); e++) {
        term_value terms[] = {{"gt", 0}, {"engine_class", engines[e].engine_class}, {"engine_instance", 0}};
        uint64_t active;
        uint64_t total;

        if (!event_config(root, pmu, "engine-active-ticks", terms, 3, &active)
            || !event_config(root, pmu, "engine-total-ticks", terms, 3, &total)) {
            continue;
        }

        cfx_value* value = cfx_catalog_add_value(catalog, CFX_HELPER_KIND_SHARE, CFX_HELPER_SOURCE_XE, -1, device, engines[e].name);

        if (value != NULL) {
            value->method = CFX_METHOD_RATIO;
            value->counters[0] = (cfx_counter_spec){(uint32_t)type, active, cpus[0]};
            value->counters[1] = (cfx_counter_spec){(uint32_t)type, total, cpus[0]};
        }
    }

    term_value gt[] = {{"gt", 0}};
    uint64_t config;
    char unit[32] = "";

    if (event_text(root, pmu, "gt-c6-residency", ".unit", unit, sizeof(unit)) && strcmp(unit, "ms") == 0
        && event_config(root, pmu, "gt-c6-residency", gt, 1, &config)) {
        cfx_value* value = cfx_catalog_add_value(catalog, CFX_HELPER_KIND_SHARE, CFX_HELPER_SOURCE_XE, -1, device, "rc6-residency");

        if (value != NULL) {
            value->method = CFX_METHOD_RATE;
            value->counters[0] = (cfx_counter_spec){(uint32_t)type, config, cpus[0]};
            value->scale = 1.0; /* milliseconds per second in 0.1 % */
        }
    }
}

void cfx_catalog_add_perf(cfx_catalog* catalog, const char* root) {
    add_rapl(catalog, root);

    char path[512];
    snprintf(path, sizeof(path), "%s" EVENT_SOURCES, root);

    DIR* directory = opendir(path);

    if (directory == NULL) {
        return;
    }

    char* pmus[64];
    size_t pmu_count = 0;

    for (struct dirent* entry = readdir(directory); entry != NULL && pmu_count < 64; entry = readdir(directory)) {
        if ((strcmp(entry->d_name, "i915") == 0 || strncmp(entry->d_name, "i915_", 5) == 0
             || strncmp(entry->d_name, "xe_", 3) == 0)
            && (pmus[pmu_count] = strdup(entry->d_name)) != NULL) {
            pmu_count++;
        }
    }

    closedir(directory);
    qsort(pmus, pmu_count, sizeof(pmus[0]), compare_names);

    for (size_t i = 0; i < pmu_count; i++) {
        if (strncmp(pmus[i], "xe_", 3) == 0) {
            add_xe(catalog, root, pmus[i]);
        } else {
            add_i915(catalog, root, pmus[i]);
        }

        free(pmus[i]);
    }

    catalog->access |= CFX_HELPER_ACCESS_PERF;
    LOG_DEBUG("catalogue: %u values", catalog->count);
}

void cfx_catalog_free(cfx_catalog* catalog) {
    free(catalog->values);
    catalog->values = NULL;
    catalog->count = 0;
    catalog->capacity = 0;
}
