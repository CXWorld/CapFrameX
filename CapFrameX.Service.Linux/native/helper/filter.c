/*
 * A seccomp filter (Documentation/userspace-api/seccomp_filter.rst) for the helper's whole life.
 *
 * The unit's SystemCallFilter= lists system calls by name and cannot look at their arguments, so
 * it cannot tell an open for reading from one for writing. This filter can: open and openat pass
 * only without O_WRONLY, O_RDWR, O_CREAT and O_TRUNC, and the calls that write at an offset or
 * reach a device in other ways (pwrite*, ioctl, truncate, mknod, open_by_handle_at, openat2,
 * whose flags it cannot see) fail with EPERM. The descriptors the helper writes to - its sockets
 * and stderr - were open before. Writing a model-specific register takes a descriptor of
 * /dev/cpu/N/msr opened for writing, or that one's WRMSR ioctl; this process can have neither.
 *
 * x86-64 only, which is where RAPL and the registers are; another architecture gets no filter
 * and says so.
 */
#define _GNU_SOURCE
#include "filter.h"

#include <errno.h>
#include <fcntl.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>
#include <sys/prctl.h>
#include <sys/syscall.h>

#include "log.h"

#if defined(__x86_64__)
#include <linux/audit.h>
#include <linux/filter.h>
#include <linux/seccomp.h>

#define WRITE_FLAGS (O_WRONLY | O_RDWR | O_CREAT | O_TRUNC)

/* The low half of an argument; the flags of open fit it on a little-endian machine. */
#define ARGUMENT(n) ((uint32_t)offsetof(struct seccomp_data, args[n]))

static const int denied[] = {
    __NR_creat,
    __NR_open_by_handle_at,
    __NR_pwrite64,
    __NR_pwritev,
#ifdef __NR_pwritev2
    __NR_pwritev2,
#endif
#ifdef __NR_openat2
    __NR_openat2,
#endif
    __NR_ioctl,
    __NR_truncate,
    __NR_ftruncate,
    __NR_mknod,
    __NR_mknodat,
};

#define DENIED_COUNT (sizeof(denied) / sizeof(denied[0]))
#define MAX_INSTRUCTIONS (16 + DENIED_COUNT + 2)

bool cfx_install_filter(void) {
    struct sock_filter program[MAX_INSTRUCTIONS];
    unsigned short n = 0;

    /* Another architecture's system call numbers mean other calls: such a call is killed. */
    program[n++] = (struct sock_filter)BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, arch));
    program[n++] = (struct sock_filter)BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, AUDIT_ARCH_X86_64, 1, 0);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_KILL_PROCESS);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, nr));

    /* The x32 numbers alias the 64-bit calls; the helper uses none of them. */
    program[n++] = (struct sock_filter)BPF_JUMP(BPF_JMP | BPF_JGE | BPF_K, 0x40000000u, 0, 1);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | EPERM);

    /* openat(dirfd, path, flags, mode) */
    program[n++] = (struct sock_filter)BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, __NR_openat, 0, 4);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_LD | BPF_W | BPF_ABS, ARGUMENT(2));
    program[n++] = (struct sock_filter)BPF_JUMP(BPF_JMP | BPF_JSET | BPF_K, WRITE_FLAGS, 0, 1);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | EACCES);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW);

    /* open(path, flags, mode) */
    program[n++] = (struct sock_filter)BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, __NR_open, 0, 4);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_LD | BPF_W | BPF_ABS, ARGUMENT(1));
    program[n++] = (struct sock_filter)BPF_JUMP(BPF_JMP | BPF_JSET | BPF_K, WRITE_FLAGS, 0, 1);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | EACCES);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW);

    /* The denied calls jump over the rest of the list and the allowing return to the denying one. */
    unsigned short first = n;

    for (size_t i = 0; i < DENIED_COUNT; i++) {
        unsigned char ahead = (unsigned char)(first + DENIED_COUNT + 1 - (n + 1));
        program[n++] = (struct sock_filter)BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, (uint32_t)denied[i], ahead, 0);
    }

    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW);
    program[n++] = (struct sock_filter)BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | EPERM);

    struct sock_fprog filter = {.len = n, .filter = program};

    if (prctl(PR_SET_NO_NEW_PRIVS, 1, 0, 0, 0) != 0 || prctl(PR_SET_SECCOMP, SECCOMP_MODE_FILTER, &filter) != 0) {
        LOG_ERROR("cannot install the system call filter: %s", strerror(errno));
        return false;
    }

    return true;
}

#else

bool cfx_install_filter(void) {
    LOG_WARN("no system call filter on this architecture");
    return true;
}

#endif
