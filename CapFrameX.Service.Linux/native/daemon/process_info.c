#define _GNU_SOURCE
#include "process_info.h"

#include <ctype.h>
#include <fcntl.h>
#include <fnmatch.h>
#include <limits.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <unistd.h>

#define MAX_ANCESTORS 24
#define MAX_LAUNCHERS 8

/* What a process name says about who launches games. Patterns are matched without regard to case. */
static const struct {
    const char* pattern;
    const char* launcher;
} LAUNCHERS[] = {
    {"steam", "Steam"},
    {"lutris", "Lutris"},
    {"lutris-wrapper*", "Lutris"},
    {"heroic", "Heroic"},
    {"legendary", "Heroic"},
    {"bottles", "Bottles"},
    {"gamescope", "Gamescope"},
    {"gamescope-wl", "Gamescope"},
    {"proton", "Proton"},
    {"wine*", "Wine"},
};

static const char* file_name(const char* path) {
    const char* slash = strrchr(path, '/');
    return slash != NULL ? slash + 1 : path;
}

/* Copies as much of a text as fits, zero-terminated and zero-padded. */
static void copy_text(char* target, size_t size, const char* source) {
    size_t length = 0;

    /* By hand: strnlen's bound may exceed the source, which gcc 16 warns of though it stops at the zero. */
    while (length < size - 1 && source[length] != '\0') {
        length++;
    }

    memset(target, 0, size);
    memcpy(target, source, length);
}

/* Reads a file of /proc into a buffer; returns the bytes read, always leaving a terminating zero. */
static size_t read_proc(pid_t pid, const char* entry, char* buffer, size_t size) {
    char path[64];
    snprintf(path, sizeof(path), "/proc/%d/%s", (int)pid, entry);

    int fd = open(path, O_RDONLY | O_CLOEXEC);

    if (fd < 0) {
        buffer[0] = '\0';
        return 0;
    }

    size_t total = 0;

    while (total < size - 1) {
        ssize_t count = read(fd, buffer + total, size - 1 - total);

        if (count <= 0) {
            break;
        }

        total += (size_t)count;
    }

    close(fd);
    buffer[total] = '\0';
    return total;
}

static void read_comm(pid_t pid, char* name, size_t size) {
    size_t length = read_proc(pid, "comm", name, size);

    if (length > 0 && name[length - 1] == '\n') {
        name[length - 1] = '\0';
    }
}

static void read_executable(pid_t pid, char* path, size_t size) {
    char link[64];
    snprintf(link, sizeof(link), "/proc/%d/exe", (int)pid);

    ssize_t length = readlink(link, path, size - 1);

    if (length < 0) {
        length = 0;
    }

    path[length] = '\0';

    /* The kernel marks an executable that was replaced on disk while it runs. */
    static const char deleted[] = " (deleted)";
    size_t suffix = sizeof(deleted) - 1;

    if ((size_t)length > suffix && strcmp(path + length - suffix, deleted) == 0) {
        path[length - suffix] = '\0';
    }
}

/* The value of one variable of a process' environment; false when it has none or hides it. */
static bool read_environment(pid_t pid, const char* variable, char* value, size_t size) {
    enum { LIMIT = 256 * 1024 }; /* Steam hands its games tens of kilobytes */
    char* environment = malloc(LIMIT);
    bool found = false;

    if (environment == NULL) {
        return false;
    }

    size_t total = read_proc(pid, "environ", environment, LIMIT);
    size_t name_length = strlen(variable);

    for (size_t offset = 0; offset < total;) {
        const char* entry = environment + offset;
        size_t length = strnlen(entry, total - offset);

        if (length > name_length && entry[name_length] == '=' && memcmp(entry, variable, name_length) == 0
            && length - name_length - 1 < size) {
            memcpy(value, entry + name_length + 1, length - name_length);
            found = true;
            break;
        }

        offset += length + 1;
    }

    free(environment);
    return found;
}

static pid_t read_parent(pid_t pid) {
    char stat[1024];

    if (read_proc(pid, "stat", stat, sizeof(stat)) == 0) {
        return -1;
    }

    /* "pid (comm) state ppid ...": comm may hold spaces and parentheses, so start at the last one. */
    const char* end = strrchr(stat, ')');
    int parent = -1;

    if (end == NULL || sscanf(end + 1, " %*c %d", &parent) != 1) {
        return -1;
    }

    return (pid_t)parent;
}

bool cfx_is_wine_loader(const char* executable_name) {
    return strcmp(executable_name, "wine") == 0 || strcmp(executable_name, "wine64") == 0
           || strcmp(executable_name, "wine-preloader") == 0 || strcmp(executable_name, "wine64-preloader") == 0;
}

static bool ends_with_exe(const char* text, size_t length) {
    return length > 4 && strncasecmp(text + length - 4, ".exe", 4) == 0;
}

/* The argument of a command line that names an .exe: the Windows program a Wine process runs. */
static const char* wine_program(const char* command_line, size_t command_line_size, size_t* length) {
    size_t offset = 0;

    while (offset < command_line_size) {
        const char* argument = command_line + offset;
        size_t argument_length = strnlen(argument, command_line_size - offset);

        if (ends_with_exe(argument, argument_length)) {
            *length = argument_length;
            return argument;
        }

        offset += argument_length + 1;
    }

    return NULL;
}

bool cfx_wine_program_name(const char* command_line, size_t command_line_size, char* name, size_t name_size) {
    size_t length;
    const char* program = wine_program(command_line, command_line_size, &length);

    if (program == NULL) {
        return false;
    }

    /* "S:\games\Game\Game.exe" as well as "/home/user/Game/Game.exe". */
    size_t start = length;

    while (start > 0 && program[start - 1] != '\\' && program[start - 1] != '/') {
        start--;
    }

    if (length - start >= name_size) {
        return false;
    }

    memset(name, 0, name_size);
    memcpy(name, program + start, length - start);
    return true;
}

bool cfx_wine_program_path(const char* command_line, size_t command_line_size, const char* wine_prefix, char* path,
                           size_t path_size) {
    char candidate[PATH_MAX];
    char resolved[PATH_MAX];
    size_t length;
    const char* program = wine_program(command_line, command_line_size, &length);

    memset(path, 0, path_size);

    if (program == NULL) {
        return false;
    }

    if (program[0] == '/') {
        /* Wine was given a path of this system. */
        if (length >= sizeof(candidate)) {
            return false;
        }

        memcpy(candidate, program, length);
        candidate[length] = '\0';
    } else {
        /* "S:\dir\Game.exe": Wine keeps each drive as a link named "s:" in the prefix, and the
         * kernel follows that link like any other. */
        bool drive = length > 3 && isalpha((unsigned char)program[0]) && program[1] == ':'
                     && (program[2] == '\\' || program[2] == '/');

        if (!drive || wine_prefix == NULL || wine_prefix[0] != '/') {
            return false;
        }

        int used = snprintf(candidate, sizeof(candidate), "%s/dosdevices/%c:/", wine_prefix,
                            tolower((unsigned char)program[0]));

        if (used < 0 || (size_t)used + (length - 3) >= sizeof(candidate)) {
            return false;
        }

        for (size_t index = 3; index < length; index++) {
            candidate[used++] = program[index] == '\\' ? '/' : program[index];
        }

        candidate[used] = '\0';
    }

    /* Only a file that is there counts: Windows names ignore case, this file system may not. */
    if (realpath(candidate, resolved) == NULL || strlen(resolved) >= path_size) {
        return false;
    }

    memcpy(path, resolved, strlen(resolved));
    return true;
}

const char* cfx_launcher_of(const char* process_name) {
    if (process_name == NULL || process_name[0] == '\0') {
        return NULL;
    }

    for (size_t index = 0; index < sizeof(LAUNCHERS) / sizeof(LAUNCHERS[0]); index++) {
        if (fnmatch(LAUNCHERS[index].pattern, process_name, FNM_CASEFOLD) == 0) {
            return LAUNCHERS[index].launcher;
        }
    }

    return NULL;
}

/* The launcher one ancestor stands for: by its executable, its comm, or the script it interprets. */
static const char* launcher_of_process(pid_t pid) {
    char path[4096];
    char comm[64];
    char command_line[1024];

    read_executable(pid, path, sizeof(path));

    const char* launcher = cfx_launcher_of(file_name(path));

    if (launcher != NULL) {
        return launcher;
    }

    read_comm(pid, comm, sizeof(comm));
    launcher = cfx_launcher_of(comm);

    if (launcher != NULL) {
        return launcher;
    }

    /* Proton and Lutris are Python scripts: "python3 /path/to/proton waitforexitandrun ...". */
    size_t size = read_proc(pid, "cmdline", command_line, sizeof(command_line));
    size_t first = strnlen(command_line, size);

    if (first + 1 < size) {
        return cfx_launcher_of(file_name(command_line + first + 1));
    }

    return NULL;
}

static void describe_launcher(pid_t pid, char* chain, size_t size) {
    const char* found[MAX_LAUNCHERS];
    int count = 0;
    pid_t current = read_parent(pid);

    for (int depth = 0; current > 1 && depth < MAX_ANCESTORS && count < MAX_LAUNCHERS; depth++) {
        const char* launcher = launcher_of_process(current);

        /* Wine and Steam each consist of several processes above a game. */
        if (launcher != NULL && (count == 0 || strcmp(found[count - 1], launcher) != 0)) {
            found[count++] = launcher;
        }

        current = read_parent(current);
    }

    chain[0] = '\0';

    /* Collected from the game upwards, written outermost first: "Steam > Proton > Wine". */
    for (int index = count - 1; index >= 0; index--) {
        size_t used = strlen(chain);
        snprintf(chain + used, size - used, "%s%s", found[index], index > 0 ? " > " : "");
    }
}

void cfx_describe_process(pid_t pid, cfx_process_info* info) {
    char comm[64];
    char command_line[8192];

    memset(info->executable_path, 0, sizeof(info->executable_path));
    memset(info->program_path, 0, sizeof(info->program_path));
    memset(info->name, 0, sizeof(info->name));
    memset(info->launcher, 0, sizeof(info->launcher));
    info->flags &= ~CFX_PROCESS_WINE;

    if (pid <= 0) {
        return;
    }

    read_executable(pid, info->executable_path, sizeof(info->executable_path));
    read_comm(pid, comm, sizeof(comm));

    const char* executable = file_name(info->executable_path);

    if (cfx_is_wine_loader(executable)) {
        info->flags |= CFX_PROCESS_WINE;

        size_t size = read_proc(pid, "cmdline", command_line, sizeof(command_line));

        /* comm is no substitute: it is cut at 15 characters ("Cyberpunk2077.e"), and a game may
         * rename its main thread ("GameThread"). It is only what is left without a command line. */
        if (!cfx_wine_program_name(command_line, size, info->name, sizeof(info->name))) {
            copy_text(info->name, sizeof(info->name), comm);
        }

        char prefix[PATH_MAX];
        bool has_prefix = read_environment(pid, "WINEPREFIX", prefix, sizeof(prefix));

        cfx_wine_program_path(command_line, size, has_prefix ? prefix : NULL, info->program_path,
                              sizeof(info->program_path));
    } else {
        copy_text(info->name, sizeof(info->name), executable[0] != '\0' ? executable : comm);
    }

    describe_launcher(pid, info->launcher, sizeof(info->launcher));
}
