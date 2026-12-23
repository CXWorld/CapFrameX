// A test program that counts what does not hold and goes on.
#pragma once

#include <cstdio>

inline int failures = 0;

#define CHECK(condition) \
    do { \
        if (!(condition)) { \
            std::fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #condition); \
            failures++; \
        } \
    } while (0)

// The same with a word on which case it was.
#define CHECK_FOR(what, condition) \
    do { \
        if (!(condition)) { \
            std::fprintf(stderr, "%s:%d: %s [%s]\n", __FILE__, __LINE__, #condition, what); \
            failures++; \
        } \
    } while (0)
