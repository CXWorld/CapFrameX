/*
 * The arithmetic of the helper's values: the grid its subscriptions sample on, the intervals it
 * grants, and the averages and roundings of "Slowly, and no raw counters".
 */
#include <stdint.h>
#include <stdio.h>

#include "capframex_helper_protocol.h"
#include "values.h"

static int failures;

#define EXPECT_EQ(actual, expected)                                                                    \
    do {                                                                                               \
        long long actual_value = (long long)(actual);                                                  \
        long long expected_value = (long long)(expected);                                              \
        if (actual_value != expected_value) {                                                          \
            fprintf(stderr, "%s:%d: %s is %lld, expected %lld\n", __FILE__, __LINE__, #actual, actual_value, \
                    expected_value);                                                                   \
            failures++;                                                                                \
        }                                                                                              \
    } while (0)

#define EXPECT_TRUE(condition)                                                     \
    do {                                                                           \
        if (!(condition)) {                                                        \
            fprintf(stderr, "%s:%d: %s is false\n", __FILE__, __LINE__, #condition); \
            failures++;                                                            \
        }                                                                          \
    } while (0)

static int64_t rate(uint64_t delta, double scale, uint64_t interval_ns, uint32_t kind) {
    int64_t value = -12345;
    EXPECT_TRUE(cfx_rate_value(delta, scale, interval_ns, kind, &value));
    return value;
}

static void grid(void) {
    /* The next grid point is strictly after now, whatever the moment of the request. */
    EXPECT_EQ(cfx_next_grid_point(1234567890ull, 100000000ull), 1300000000ull);
    EXPECT_EQ(cfx_next_grid_point(1300000000ull, 100000000ull), 1400000000ull);
    EXPECT_EQ(cfx_next_grid_point(1, 250000000ull), 250000000ull);
}

static void intervals(void) {
    /* Nobody gets values more often than every 100 ms. */
    EXPECT_EQ(cfx_granted_interval_ms(10, 0), 100);
    EXPECT_EQ(cfx_granted_interval_ms(0, 100), 100);
    EXPECT_EQ(cfx_granted_interval_ms(99, 100), 100);
    EXPECT_EQ(cfx_granted_interval_ms(250, 100), 250);

    /* Registers are read at most once a second however often they are asked. */
    EXPECT_EQ(cfx_granted_interval_ms(250, CFX_HELPER_REGISTER_INTERVAL_MS), 1000);
    EXPECT_EQ(cfx_granted_interval_ms(2000, CFX_HELPER_REGISTER_INTERVAL_MS), 2000);

    EXPECT_EQ(cfx_granted_interval_ms(600000, 100), CFX_HELPER_MAX_INTERVAL_MS);
}

static void power(void) {
    /* RAPL counts in units of 2^-32 J; 18.523 W over 250 ms, in 0.01 W. */
    double joules = 2.3283064365386962890625e-10;
    uint64_t counts = (uint64_t)(18.523 * 0.25 / joules);

    EXPECT_EQ(rate(counts, joules * 100, 250000000ull, CFX_HELPER_KIND_POWER), 1852);

    /* A hundredth of a watt is the finest a power gets, half of one rounds away from zero. */
    EXPECT_EQ(rate(1004, 0.01, 1000000000ull, CFX_HELPER_KIND_POWER), 10);
    EXPECT_EQ(cfx_round_value(10.5, CFX_HELPER_KIND_POWER), 11);
    EXPECT_EQ(cfx_round_value(-10.5, CFX_HELPER_KIND_VOLTAGE), -11);
    EXPECT_EQ(cfx_round_value(10.49, CFX_HELPER_KIND_POWER), 10);

    /* An idle package. */
    EXPECT_EQ(rate(0, joules * 100, 1000000000ull, CFX_HELPER_KIND_POWER), 0);
}

static void shares(void) {
    /* Busy nanoseconds over the interval, in 0.1 %. */
    EXPECT_EQ(rate(99920000ull, 1e-6, 100000000ull, CFX_HELPER_KIND_SHARE), 999);
    EXPECT_EQ(rate(47000000ull, 1e-6, 1000000000ull, CFX_HELPER_KIND_SHARE), 47);

    /* A counter that ran a little ahead of the clock is still at most 100 %. */
    EXPECT_EQ(rate(100100000ull, 1e-6, 100000000ull, CFX_HELPER_KIND_SHARE), 1000);

    /* Busy ticks over all ticks. */
    int64_t value = -1;
    EXPECT_TRUE(cfx_ratio_value(731, 1000, &value));
    EXPECT_EQ(value, 731);
    EXPECT_TRUE(cfx_ratio_value(1, 3, &value));
    EXPECT_EQ(value, 333);
    EXPECT_TRUE(!cfx_ratio_value(5, 0, &value));
}

static void frequencies(void) {
    /* i915 counts MHz times seconds: 1349.5 MHz over 4 s. */
    EXPECT_EQ(rate(5398, 1.0, 4000000000ull, CFX_HELPER_KIND_FREQUENCY), 1350);
    EXPECT_EQ(rate(134, 1.0, 100000000ull, CFX_HELPER_KIND_FREQUENCY), 1340);
}

static void empty_interval(void) {
    int64_t value = 7;
    EXPECT_TRUE(!cfx_rate_value(100, 1.0, 0, CFX_HELPER_KIND_POWER, &value));
    EXPECT_EQ(value, 7);
}

int main(void) {
    grid();
    intervals();
    power();
    shares();
    frequencies();
    empty_interval();

    if (failures > 0) {
        fprintf(stderr, "%d failures\n", failures);
        return 1;
    }

    printf("helper values: all passed\n");
    return 0;
}
