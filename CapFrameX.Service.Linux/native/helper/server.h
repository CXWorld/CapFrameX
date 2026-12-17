#ifndef CAPFRAMEX_HELPER_SERVER_H
#define CAPFRAMEX_HELPER_SERVER_H

#include <stdint.h>
#include <sys/types.h>

#include "catalog.h"
#include "counters.h"
#include "registers.h"

typedef struct {
    int listen_fd;              /* a listening SOCK_SEQPACKET socket */
    uid_t uid;                  /* the one user whose processes may connect */
    const cfx_catalog* catalog; /* what the helper offers */
    cfx_counter_source* counters;
    cfx_register_source* registers; /* the low-level helper's; NULL for the perf helper */
    const char* root;               /* "" on a real machine */
    uint32_t idle_exit_ms;      /* leave this long after the last client */
} cfx_server_config;

/* Serves until the last client is gone for idle_exit_ms, or a signal ends it. Returns the exit code. */
int cfx_server_run(const cfx_server_config* config);

#endif /* CAPFRAMEX_HELPER_SERVER_H */
