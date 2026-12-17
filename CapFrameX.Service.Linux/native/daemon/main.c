/*
 * capframex-daemon: passes the frames of the CapFrameX Vulkan layer on to the CapFrameX service.
 * Runs as the logged-in user, never as root; see server.c for what it does and README.md for how
 * it is started.
 */
#define _GNU_SOURCE
#include <getopt.h>
#include <pwd.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#include "capframex_protocol.h"
#include "log.h"
#include "server.h"

static void print_usage(const char* program) {
    printf("Usage: %s [options]\n"
           "\n"
           "Options:\n"
           "  -s, --socket-dir DIR  directory of the two sockets\n"
           "                        (default: $" CFX_SOCKET_DIRECTORY_ENV ", else ~/" CFX_SOCKET_DIRECTORY ")\n"
           "  -d, --debug           log every connection detail\n"
           "  -v, --version         print the version and exit\n"
           "  -h, --help            print this help and exit\n",
           program);
}

/* The directory the layers look in, which is what the daemon has to serve. */
static bool default_directory(char* directory, size_t size) {
    const char* configured = getenv(CFX_SOCKET_DIRECTORY_ENV);

    if (configured != NULL && configured[0] == '/') {
        return snprintf(directory, size, "%s", configured) < (int)size;
    }

    const char* home = getenv("HOME");

    if (home == NULL || home[0] != '/') {
        struct passwd* user = getpwuid(getuid());
        home = user != NULL ? user->pw_dir : NULL;
    }

    return home != NULL && snprintf(directory, size, "%s/%s", home, CFX_SOCKET_DIRECTORY) < (int)size;
}

int main(int argc, char* argv[]) {
    static const struct option options[] = {
        {"socket-dir", required_argument, NULL, 's'},
        {"debug", no_argument, NULL, 'd'},
        {"version", no_argument, NULL, 'v'},
        {"help", no_argument, NULL, 'h'},
        {NULL, 0, NULL, 0},
    };
    char directory[512] = "";
    int option;

    setvbuf(stderr, NULL, _IOLBF, 0);

    while ((option = getopt_long(argc, argv, "s:dvh", options, NULL)) != -1) {
        switch (option) {
            case 's':
                if (optarg[0] != '/' || snprintf(directory, sizeof(directory), "%s", optarg) >= (int)sizeof(directory)) {
                    fprintf(stderr, "--socket-dir takes an absolute path of at most %zu characters\n",
                            sizeof(directory) - 1);
                    return 2;
                }
                break;

            case 'd':
                cfx_debug_logging = true;
                break;

            case 'v':
                printf("capframex-daemon %s (protocol %u)\n", CFX_DAEMON_VERSION_TEXT, CFX_PROTOCOL_VERSION);
                return 0;

            case 'h':
                print_usage(argv[0]);
                return 0;

            default:
                print_usage(argv[0]);
                return 2;
        }
    }

    if (getuid() == 0) {
        fprintf(stderr, "capframex-daemon serves the games of one user and does not run as root.\n");
        return 2;
    }

    if (directory[0] == '\0' && !default_directory(directory, sizeof(directory))) {
        LOG_ERROR("no home directory to put the sockets in; use --socket-dir");
        return 1;
    }

    return cfx_server_run(directory);
}
