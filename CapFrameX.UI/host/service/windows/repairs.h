#pragma once

#include <windows.h>

#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>

#include "installation.h"

// What the desktop program does about a service that does not come up (UI plan 6.2a, "The service"). Each is one of the user's clicks.
namespace cx::service {

enum class TaskSetUp { Done, Cancelled, Refused, Failed };

// Has the service of this installation set up its scheduled task: Windows asks the user for administrator rights. Waits for the end of it, so not for the
// thread of a window. Refused is the service's own word: this copy lies where other programs could change it, or a part of it is missing.
TaskSetUp SetUpTask(const Installation& installation, HWND window);
// What its end means.
TaskSetUp TaskSetUpBy(DWORD exitCode);

// A port nobody listens on, near the service's own; nothing where all of them are taken.
std::optional<std::uint16_t> FindFreePort();

// Has the service take that port from its next start on: as a variable of the user, which its starter lets through. `environment` is the key with the user's
// variables.
bool ChoosePort(std::uint16_t port, HKEY environment);
bool ChoosePort(std::uint16_t port);

// The service's log, or nothing where there is none.
std::optional<std::filesystem::path> FindLog(const Installation& installation);
// Its last lines, whole ones; nothing where there is none or it is empty.
std::optional<std::string> EndOfLog(const Installation& installation);

}  // namespace cx::service
