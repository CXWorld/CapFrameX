#ifndef CAPFRAMEX_HELPER_VALUES_H
#define CAPFRAMEX_HELPER_VALUES_H

#include <stdbool.h>
#include <stdint.h>

/*
 * The arithmetic of the values the helper hands out: averages over an interval, rounded to the
 * unit of their kind (capframex_helper_protocol.h, cfx_helper_kind). Pure, so it is tested alone.
 */

/* The grid point after `now_ns` on a grid of `interval_ns`: the next moment a subscription samples. */
uint64_t cfx_next_grid_point(uint64_t now_ns, uint64_t interval_ns);

/* The interval a subscription gets: what it asked for, kept between the shortest its values allow
 * (at least CFX_HELPER_MIN_INTERVAL_MS) and CFX_HELPER_MAX_INTERVAL_MS. */
uint32_t cfx_granted_interval_ms(uint32_t asked_ms, uint32_t shortest_ms);

/*
 * The average rate of a counter over an interval in the unit of the value's kind: `delta` counts
 * over `interval_ns`, where one count per second is `scale` units. False when the interval is
 * empty. Shares are kept between 0 and 100 %.
 */
bool cfx_rate_value(uint64_t delta, double scale, uint64_t interval_ns, uint32_t kind, int64_t* value);

/* The share of two counters that run together, busy ticks over all ticks, in 0.1 %. False when
 * the second did not move. */
bool cfx_ratio_value(uint64_t numerator, uint64_t denominator, int64_t* value);

/* A number in the unit of its kind, rounded half away from zero; shares kept between 0 and 1000. */
int64_t cfx_round_value(double units, uint32_t kind);

#endif /* CAPFRAMEX_HELPER_VALUES_H */
