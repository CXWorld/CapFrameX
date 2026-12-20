/* A test program that counts what does not hold and goes on. */
#ifndef CAPFRAMEX_TESTS_CHECK_H
#define CAPFRAMEX_TESTS_CHECK_H

#include <stdio.h>

static int failures;

#define CHECK(condition) \
    do { \
        if (!(condition)) { \
            fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition); \
            failures++; \
        } \
    } while (0)

#endif /* CAPFRAMEX_TESTS_CHECK_H */
