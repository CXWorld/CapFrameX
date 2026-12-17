#include "values.h"

#include <math.h>

#include "capframex_helper_protocol.h"

#define PER_MILLE_MAX 1000

uint64_t cfx_next_grid_point(uint64_t now_ns, uint64_t interval_ns) {
    if (interval_ns == 0) {
        return now_ns;
    }

    /* Strictly after now: a subscription made on a grid point does not sample at once. */
    return (now_ns / interval_ns + 1) * interval_ns;
}

uint32_t cfx_granted_interval_ms(uint32_t asked_ms, uint32_t shortest_ms) {
    uint32_t floor = shortest_ms > CFX_HELPER_MIN_INTERVAL_MS ? shortest_ms : CFX_HELPER_MIN_INTERVAL_MS;

    if (floor > CFX_HELPER_MAX_INTERVAL_MS) {
        floor = CFX_HELPER_MAX_INTERVAL_MS;
    }

    if (asked_ms < floor) {
        return floor;
    }

    return asked_ms > CFX_HELPER_MAX_INTERVAL_MS ? CFX_HELPER_MAX_INTERVAL_MS : asked_ms;
}

int64_t cfx_round_value(double units, uint32_t kind) {
    if (!isfinite(units)) {
        return 0;
    }

    if (kind == CFX_HELPER_KIND_SHARE) {
        units = units < 0 ? 0 : units > PER_MILLE_MAX ? PER_MILLE_MAX : units;
    }

    /* Far beyond any power, clock or voltage; keeps the conversion defined. */
    if (units > 9.0e15) {
        units = 9.0e15;
    } else if (units < -9.0e15) {
        units = -9.0e15;
    }

    return (int64_t)(units < 0 ? units - 0.5 : units + 0.5);
}

bool cfx_rate_value(uint64_t delta, double scale, uint64_t interval_ns, uint32_t kind, int64_t* value) {
    if (interval_ns == 0) {
        return false;
    }

    double seconds = (double)interval_ns / 1e9;
    *value = cfx_round_value((double)delta * scale / seconds, kind);
    return true;
}

bool cfx_ratio_value(uint64_t numerator, uint64_t denominator, int64_t* value) {
    if (denominator == 0) {
        return false;
    }

    *value = cfx_round_value((double)numerator / (double)denominator * PER_MILLE_MAX, CFX_HELPER_KIND_SHARE);
    return true;
}
