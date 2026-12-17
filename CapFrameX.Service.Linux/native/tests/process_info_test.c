/* What the daemon makes of process names and command lines; no process is asked. */
#define _GNU_SOURCE
#include <fcntl.h>
#include <limits.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>

#include "process_info.h"

static int failures;

#define CHECK(condition)                                                    \
    do {                                                                    \
        if (!(condition)) {                                                 \
            fprintf(stderr, "%s:%d: failed: %s\n", __FILE__, __LINE__, #condition); \
            failures++;                                                     \
        }                                                                   \
    } while (0)

/* A command line as /proc/<pid>/cmdline holds it: the arguments, each followed by a zero byte. */
#define COMMAND_LINE(text) text, sizeof(text)

static void wine_program_names(void) {
    char name[256];

    CHECK(cfx_wine_program_name(COMMAND_LINE("Z:\\home\\user\\Games\\Cyberpunk 2077\\bin\\x64\\Cyberpunk2077.exe\0-fullscreen"),
                                name, sizeof(name)));
    CHECK(strcmp(name, "Cyberpunk2077.exe") == 0);

    CHECK(cfx_wine_program_name(COMMAND_LINE("/home/user/.steam/steamapps/common/Game/Game.EXE"), name, sizeof(name)));
    CHECK(strcmp(name, "Game.EXE") == 0);

    /* Not the loader's own path, but the program it was given. */
    CHECK(cfx_wine_program_name(COMMAND_LINE("/usr/bin/wine64-preloader\0/usr/bin/wine64\0C:\\windows\\system32\\notepad.exe"),
                                name, sizeof(name)));
    CHECK(strcmp(name, "notepad.exe") == 0);

    CHECK(cfx_wine_program_name(COMMAND_LINE("bare.exe"), name, sizeof(name)));
    CHECK(strcmp(name, "bare.exe") == 0);

    CHECK(!cfx_wine_program_name(COMMAND_LINE("/usr/bin/wineserver\0-f"), name, sizeof(name)));
    CHECK(!cfx_wine_program_name("", 0, name, sizeof(name)));
    CHECK(!cfx_wine_program_name(COMMAND_LINE(".exe"), name, sizeof(name)));

    /* A name that does not fit is no name, rather than half of one. */
    char small[8];
    CHECK(!cfx_wine_program_name(COMMAND_LINE("C:\\LongProgramName.exe"), small, sizeof(small)));

    /* No terminating zero within the given size: nothing beyond it is read. */
    CHECK(cfx_wine_program_name("C:\\a.exeXYZ", 8, name, sizeof(name)));
    CHECK(strcmp(name, "a.exe") == 0);
}

static void touch(const char* path) {
    int fd = open(path, O_CREAT | O_WRONLY, 0600);

    if (fd >= 0) {
        close(fd);
    }
}

/* A Wine prefix as Proton builds it: drive S: is the Steam library, drive C: lies in the prefix. */
static void wine_program_paths(void) {
    char root[] = "/tmp/cfx-wine-XXXXXX";
    char prefix[64];
    char entry[512];
    char expected[512];
    char path[4096];
    char command[512];

    CHECK(mkdtemp(root) != NULL);
    snprintf(prefix, sizeof(prefix), "%s/pfx", root);
    snprintf(entry, sizeof(entry), "mkdir -p '%s/dosdevices' '%s/drive_c/Program Files/Tool' '%s/library/steamapps/common/Game/Bin'",
             prefix, prefix, root);
    CHECK(system(entry) == 0);
    snprintf(entry, sizeof(entry), "%s/dosdevices/s:", prefix);
    snprintf(expected, sizeof(expected), "%s/library", root);
    CHECK(symlink(expected, entry) == 0);
    snprintf(entry, sizeof(entry), "%s/dosdevices/c:", prefix);
    CHECK(symlink("../drive_c", entry) == 0);
    snprintf(entry, sizeof(entry), "%s/library/steamapps/common/Game/Bin/Game-Win64-Shipping.exe", root);
    touch(entry);
    snprintf(expected, sizeof(expected), "%s/drive_c/Program Files/Tool/tool.exe", prefix);
    touch(expected);

    /* The command line of a Proton game: the drive letter leads through the prefix to the library. */
    CHECK(cfx_wine_program_path(COMMAND_LINE("S:\\steamapps\\common\\Game\\Bin\\Game-Win64-Shipping.exe\0Game\0"), prefix,
                                path, sizeof(path)));
    CHECK(strcmp(path, entry) == 0);

    /* A relative drive link, an upper-case letter and forward slashes. */
    CHECK(cfx_wine_program_path(COMMAND_LINE("C:/Program Files/Tool/tool.exe"), prefix, path, sizeof(path)));
    CHECK(strcmp(path, expected) == 0);

    /* A path of this system needs no prefix. */
    CHECK(cfx_wine_program_path(entry, strlen(entry) + 1, NULL, path, sizeof(path)));
    CHECK(strcmp(path, entry) == 0);

    /* Nothing is made up: no prefix, an unknown drive, a file that is not there, no program. */
    CHECK(!cfx_wine_program_path(COMMAND_LINE("S:\\steamapps\\common\\Game\\Bin\\Game-Win64-Shipping.exe"), NULL, path,
                                 sizeof(path)));
    CHECK(path[0] == '\0');
    CHECK(!cfx_wine_program_path(COMMAND_LINE("X:\\Game.exe"), prefix, path, sizeof(path)));
    CHECK(!cfx_wine_program_path(COMMAND_LINE("S:\\steamapps\\common\\Game\\Bin\\Missing.exe"), prefix, path, sizeof(path)));
    CHECK(!cfx_wine_program_path(COMMAND_LINE("/nonexistent/place/game.exe"), prefix, path, sizeof(path)));
    CHECK(!cfx_wine_program_path(COMMAND_LINE("wineserver\0-f"), prefix, path, sizeof(path)));
    CHECK(!cfx_wine_program_path(COMMAND_LINE("Game.exe"), prefix, path, sizeof(path)));

    /* A path that does not fit is no path. */
    char small[16];
    CHECK(!cfx_wine_program_path(COMMAND_LINE("C:/Program Files/Tool/tool.exe"), prefix, small, sizeof(small)));
    CHECK(small[0] == '\0');

    snprintf(command, sizeof(command), "rm -rf '%s'", root);
    CHECK(system(command) == 0);
}

static void wine_loaders(void) {
    CHECK(cfx_is_wine_loader("wine64-preloader"));
    CHECK(cfx_is_wine_loader("wine-preloader"));
    CHECK(cfx_is_wine_loader("wine64"));
    CHECK(cfx_is_wine_loader("wine"));
    CHECK(!cfx_is_wine_loader("wineserver"));
    CHECK(!cfx_is_wine_loader("winecfg"));
    CHECK(!cfx_is_wine_loader(""));
}

static void launchers(void) {
    CHECK(strcmp(cfx_launcher_of("steam"), "Steam") == 0);
    CHECK(strcmp(cfx_launcher_of("Steam"), "Steam") == 0);
    CHECK(strcmp(cfx_launcher_of("proton"), "Proton") == 0);
    CHECK(strcmp(cfx_launcher_of("wine64-preloader"), "Wine") == 0);
    CHECK(strcmp(cfx_launcher_of("wineserver"), "Wine") == 0);
    CHECK(strcmp(cfx_launcher_of("gamescope-wl"), "Gamescope") == 0);
    CHECK(strcmp(cfx_launcher_of("lutris-wrapper: Some Game"), "Lutris") == 0);
    CHECK(strcmp(cfx_launcher_of("heroic"), "Heroic") == 0);
    CHECK(cfx_launcher_of("steamwebhelper") == NULL);
    CHECK(cfx_launcher_of("bash") == NULL);
    CHECK(cfx_launcher_of("") == NULL);
    CHECK(cfx_launcher_of(NULL) == NULL);
}

int main(void) {
    wine_program_names();
    wine_program_paths();
    wine_loaders();
    launchers();

    if (failures > 0) {
        fprintf(stderr, "%d check(s) failed\n", failures);
        return 1;
    }

    printf("process_info: all checks passed\n");
    return 0;
}
