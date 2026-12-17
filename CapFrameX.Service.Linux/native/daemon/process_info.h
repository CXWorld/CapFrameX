#ifndef CAPFRAMEX_DAEMON_PROCESS_INFO_H
#define CAPFRAMEX_DAEMON_PROCESS_INFO_H

#include <stdbool.h>
#include <stddef.h>
#include <sys/types.h>

#include "capframex_protocol.h"

/*
 * Fills in what /proc says about a process: executable_path, program_path, name, flags and launcher of `info`.
 * Nothing else of `info` is touched. A process that cannot be read (it exited, or it is hidden)
 * keeps empty fields; the caller still has its process id.
 */
void cfx_describe_process(pid_t pid, cfx_process_info* info);

/*
 * The file name of the Windows program a Wine process runs, taken from a command line as
 * /proc/<pid>/cmdline holds it: arguments separated by zero bytes. Wine puts the program first,
 * as a Windows or a Unix path. Returns false when no argument names an .exe.
 */
bool cfx_wine_program_name(const char* command_line, size_t command_line_size, char* name, size_t name_size);

/*
 * The same program as a path of this system. A path Wine was given as such is taken as it is; a
 * Windows path is followed through its drive, which Wine keeps as the link
 * <wine_prefix>/dosdevices/<letter>: (Proton maps the Steam library to S:). Returns false, and
 * leaves `path` empty, unless that leads to a file that exists. `wine_prefix` may be NULL.
 */
bool cfx_wine_program_path(const char* command_line, size_t command_line_size, const char* wine_prefix, char* path,
                           size_t path_size);

/* Whether the file name of an executable is one of Wine's loaders. */
bool cfx_is_wine_loader(const char* executable_name);

/* The launcher a process name stands for ("Steam", "Proton", ...), or NULL. */
const char* cfx_launcher_of(const char* process_name);

#endif /* CAPFRAMEX_DAEMON_PROCESS_INFO_H */
