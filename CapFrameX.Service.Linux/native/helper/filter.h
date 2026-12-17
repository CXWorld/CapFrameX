#ifndef CAPFRAMEX_HELPER_FILTER_H
#define CAPFRAMEX_HELPER_FILTER_H

#include <stdbool.h>

/*
 * The helper's own system call filter, installed before it serves anyone: no file is opened for
 * writing, nothing is created or truncated, no positional write and no ioctl. So no device - a
 * register least of all - can be written through this process, whatever its capabilities and
 * whatever its unit's filter says. False when the kernel refused the filter.
 */
bool cfx_install_filter(void);

#endif /* CAPFRAMEX_HELPER_FILTER_H */
