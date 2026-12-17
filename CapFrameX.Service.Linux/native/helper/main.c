/*
 * capframex-telemetry-helper: reads the values the kernel keeps from an ordinary user - the RAPL
 * energy counters, the Intel GPU's engine counters - for the CapFrameX service of one user, and
 * hands out averages, never counters. Started by systemd through socket activation with one
 * capability (CAP_PERFMON) as a dynamic user; see server.c for what it does, the units in
 * packaging/ for how it runs, and protocol/capframex_helper_protocol.h for what it says.
 */
#define _GNU_SOURCE
#include <errno.h>
#include <fcntl.h>
#include <getopt.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/un.h>
#include <unistd.h>

#include "capframex_helper_protocol.h"
#include "catalog.h"
#include "counters.h"
#include "filter.h"
#include "log.h"
#include "registers.h"
#include "server.h"

#ifdef CFX_HELPER_TESTING
#include "fake_counters.h"
#endif

#ifndef CFX_HELPER_VERSION_TEXT
#define CFX_HELPER_VERSION_TEXT "2.0.0"
#endif

/* The first descriptor systemd passes (sd_listen_fds(3)); the helper needs no libsystemd for it. */
#define LISTEN_FDS_START 3

static void print_usage(const char* program) {
    printf("Usage: %s --uid UID [options]\n"
           "\n"
           "Options:\n"
           "  -u, --uid UID         the user whose processes may connect (required)\n"
           "  -s, --socket PATH     listen on PATH instead of the socket systemd passes\n"
           "  -l, --lowlevel        read registers (the low-level unit) instead of perf counters\n"
           "  -d, --debug           log every connection detail\n"
           "  -v, --version         print the version and exit\n"
           "  -h, --help            print this help and exit\n"
#ifdef CFX_HELPER_TESTING
           "\n"
           "Test build only:\n"
           "  --root DIR            read sysfs below DIR\n"
           "  --fake-counters       read counters from DIR/fake-counters\n"
           "  --fake-registers      read registers from DIR/fake-registers\n"
           "  --cpu VENDOR:FAMILY:MODEL  the processor CPUID names\n"
           "  --idle-exit-ms MS     leave MS after the last client instead of 10 s\n"
           "  --check-filter PATH   install the filter, try to open PATH for writing and for reading\n"
#endif
           ,
           program);
}

/* The listening socket systemd passes, when it passed one. */
static int systemd_socket(void) {
    const char* pid = getenv("LISTEN_PID");
    const char* fds = getenv("LISTEN_FDS");

    if (pid == NULL || fds == NULL || strtol(pid, NULL, 10) != (long)getpid() || strtol(fds, NULL, 10) < 1) {
        return -1;
    }

    unsetenv("LISTEN_PID");
    unsetenv("LISTEN_FDS");
    unsetenv("LISTEN_FDNAMES");

    int type = 0;
    int listening = 0;
    socklen_t length = sizeof(type);

    if (getsockopt(LISTEN_FDS_START, SOL_SOCKET, SO_TYPE, &type, &length) != 0 || type != SOCK_SEQPACKET) {
        LOG_ERROR("the socket systemd passed is not a SOCK_SEQPACKET socket");
        return -1;
    }

    length = sizeof(listening);

    if (getsockopt(LISTEN_FDS_START, SOL_SOCKET, SO_ACCEPTCONN, &listening, &length) != 0 || !listening) {
        LOG_ERROR("the socket systemd passed is not listening");
        return -1;
    }

    fcntl(LISTEN_FDS_START, F_SETFD, FD_CLOEXEC);
    return LISTEN_FDS_START;
}

/* A socket of its own, for tests and for a run by hand: only the user may connect. */
static int own_socket(const char* path) {
    struct sockaddr_un address = {.sun_family = AF_UNIX};

    if (strlen(path) >= sizeof(address.sun_path)) {
        LOG_ERROR("socket path too long: %s", path);
        return -1;
    }

    snprintf(address.sun_path, sizeof(address.sun_path), "%s", path);

    int fd = socket(AF_UNIX, SOCK_SEQPACKET | SOCK_CLOEXEC, 0);

    if (fd < 0) {
        LOG_ERROR("socket: %s", strerror(errno));
        return -1;
    }

    unlink(path);
    mode_t mask = umask(0177);
    int bound = bind(fd, (struct sockaddr*)&address, sizeof(address));
    umask(mask);

    if (bound != 0 || listen(fd, 16) != 0) {
        LOG_ERROR("cannot listen on %s: %s", path, strerror(errno));
        close(fd);
        return -1;
    }

    return fd;
}

int main(int argc, char* argv[]) {
    enum { OPTION_ROOT = 256, OPTION_FAKE_COUNTERS, OPTION_FAKE_REGISTERS, OPTION_CPU, OPTION_IDLE_EXIT, OPTION_CHECK_FILTER };
    static const struct option options[] = {
        {"uid", required_argument, NULL, 'u'},
        {"socket", required_argument, NULL, 's'},
        {"lowlevel", no_argument, NULL, 'l'},
        {"debug", no_argument, NULL, 'd'},
        {"version", no_argument, NULL, 'v'},
        {"help", no_argument, NULL, 'h'},
#ifdef CFX_HELPER_TESTING
        {"root", required_argument, NULL, OPTION_ROOT},
        {"fake-counters", no_argument, NULL, OPTION_FAKE_COUNTERS},
        {"fake-registers", no_argument, NULL, OPTION_FAKE_REGISTERS},
        {"cpu", required_argument, NULL, OPTION_CPU},
        {"idle-exit-ms", required_argument, NULL, OPTION_IDLE_EXIT},
        {"check-filter", required_argument, NULL, OPTION_CHECK_FILTER},
#endif
        {NULL, 0, NULL, 0},
    };

    long uid = -1;
    const char* socket_path = NULL;
    const char* root = "";
    bool fake = false;
    bool fake_registers = false;
    bool lowlevel = false;
    cfx_cpu_identity identity = cfx_cpuid();
    const char* check_filter = NULL;
    uint32_t idle_exit_ms = CFX_HELPER_IDLE_EXIT_MS;
    int option;

    setvbuf(stderr, NULL, _IOLBF, 0);

    while ((option = getopt_long(argc, argv, "u:s:ldvh", options, NULL)) != -1) {
        switch (option) {
            case 'u': {
                char* end;
                errno = 0;
                uid = strtol(optarg, &end, 10);

                if (errno != 0 || *end != '\0' || uid < 0 || uid > 0x7fffffffL) {
                    fprintf(stderr, "--uid takes a numeric user id\n");
                    return 2;
                }

                break;
            }

            case 's':
                socket_path = optarg;
                break;

            case 'l':
                lowlevel = true;
                break;

            case 'd':
                cfx_debug_logging = true;
                break;

            case 'v':
                printf("capframex-telemetry-helper %s (protocol %u)\n", CFX_HELPER_VERSION_TEXT,
                       CFX_HELPER_PROTOCOL_VERSION);
                return 0;

            case 'h':
                print_usage(argv[0]);
                return 0;

            case OPTION_ROOT:
                root = optarg;
                break;

            case OPTION_FAKE_COUNTERS:
                fake = true;
                break;

            case OPTION_FAKE_REGISTERS:
                fake_registers = true;
                break;

            case OPTION_CPU:
                if (sscanf(optarg, "%12[^:]:%u:%u", identity.vendor, &identity.family, &identity.model) != 3) {
                    fprintf(stderr, "--cpu takes VENDOR:FAMILY:MODEL\n");
                    return 2;
                }
                break;

            case OPTION_IDLE_EXIT:
                idle_exit_ms = (uint32_t)strtoul(optarg, NULL, 10);
                break;

            case OPTION_CHECK_FILTER:
                check_filter = optarg;
                break;

            default:
                print_usage(argv[0]);
                return 2;
        }
    }

    if (check_filter != NULL) {
        if (!cfx_install_filter()) {
            return 1;
        }

        int writing = open(check_filter, O_WRONLY | O_CLOEXEC);
        int writing_error = errno;
        int reading = open(check_filter, O_RDONLY | O_CLOEXEC);

        printf("write %s, read %s\n", writing >= 0 ? "opened" : strerror(writing_error),
               reading >= 0 ? "opened" : strerror(errno));
        return writing < 0 && writing_error == EACCES && reading >= 0 ? 0 : 1;
    }

    if (uid < 0) {
        print_usage(argv[0]);
        return 2;
    }

    if (getuid() == 0) {
        fprintf(stderr, "capframex-telemetry-helper runs as a dynamic user with single capabilities, not as root.\n");
        return 2;
    }

    int listen_fd = socket_path != NULL ? own_socket(socket_path) : systemd_socket();

    if (listen_fd < 0) {
        if (socket_path == NULL) {
            LOG_ERROR("no socket: start the helper through its socket unit, or give --socket");
        }

        return 1;
    }

    if (!cfx_install_filter()) {
        return 1;
    }

    cfx_catalog catalog = {0};
    cfx_counter_source* counters = cfx_perf_counters();
    cfx_register_source* registers = NULL;

    if (lowlevel) {
        cfx_catalog_add_registers(&catalog, root, identity);
        registers = cfx_msr_registers();
    } else {
        cfx_catalog_add_perf(&catalog, root);
    }

#ifdef CFX_HELPER_TESTING
    if (fake) {
        counters = cfx_fake_counters(root);
    }

    if (fake_registers && registers != NULL) {
        registers = cfx_fake_registers(root);
    }
#else
    (void)fake;
    (void)fake_registers;
#endif

    cfx_server_config config = {
        .listen_fd = listen_fd,
        .uid = (uid_t)uid,
        .catalog = &catalog,
        .counters = counters,
        .registers = registers,
        .root = root,
        .idle_exit_ms = idle_exit_ms,
    };

    int code = cfx_server_run(&config);

    cfx_catalog_free(&catalog);

    if (socket_path != NULL) {
        unlink(socket_path);
    }

    return code;
}
