#pragma once

#include <filesystem>
#include <optional>

namespace cx::service {

// Where the parts of an installation lie: the service in a folder of its own beside the desktop program.
struct Installation {
    std::filesystem::path service;  // the service's folder
    std::filesystem::path starter;  // what the task runs
    std::filesystem::path runtime;  // where the running service leaves port and token
    bool portable = false;

    // The one that belongs to a desktop program in `host`. Nothing where Windows does not say where the user's files are.
    static std::optional<Installation> Of(const std::filesystem::path& host);

    // The one whose service lies in `service`.
    static std::optional<Installation> WithService(const std::filesystem::path& service);
};

}  // namespace cx::service
