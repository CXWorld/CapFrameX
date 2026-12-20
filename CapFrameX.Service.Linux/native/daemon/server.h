#ifndef CAPFRAMEX_DAEMON_SERVER_H
#define CAPFRAMEX_DAEMON_SERVER_H

#include <stdbool.h>

#define CFX_DAEMON_VERSION 4u
#define CFX_DAEMON_VERSION_TEXT "2.2.0"

/*
 * Runs the daemon in the given directory until SIGTERM or SIGINT: creates the two sockets there,
 * serves layers and clients, and removes the sockets again.
 *
 * Returns 0 after an orderly stop and also when another daemon already serves the directory;
 * 1 when the sockets could not be set up.
 */
int cfx_server_run(const char* socket_directory);

#endif /* CAPFRAMEX_DAEMON_SERVER_H */
