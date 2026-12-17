#ifndef CAPFRAMEX_HELPER_FAKE_COUNTERS_H
#define CAPFRAMEX_HELPER_FAKE_COUNTERS_H

#include "counters.h"

/* Counters read from files below root, for the tests; see fake_counters.c. */
cfx_counter_source* cfx_fake_counters(const char* root);

#endif /* CAPFRAMEX_HELPER_FAKE_COUNTERS_H */
