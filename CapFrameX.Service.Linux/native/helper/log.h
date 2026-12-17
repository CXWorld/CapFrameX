#ifndef CAPFRAMEX_HELPER_LOG_H
#define CAPFRAMEX_HELPER_LOG_H

#include <stdbool.h>
#include <stdio.h>

/* The helper logs to stderr, one line per event; systemd's journal adds time and unit. */
extern bool cfx_debug_logging;

#define LOG_INFO(format, ...) fprintf(stderr, "[info] " format "\n", ##__VA_ARGS__)
#define LOG_WARN(format, ...) fprintf(stderr, "[warn] " format "\n", ##__VA_ARGS__)
#define LOG_ERROR(format, ...) fprintf(stderr, "[error] " format "\n", ##__VA_ARGS__)
#define LOG_DEBUG(format, ...)                                      \
    do {                                                            \
        if (cfx_debug_logging) {                                    \
            fprintf(stderr, "[debug] " format "\n", ##__VA_ARGS__); \
        }                                                           \
    } while (0)

#endif /* CAPFRAMEX_HELPER_LOG_H */
