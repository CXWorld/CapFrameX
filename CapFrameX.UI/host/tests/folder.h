// A place in the folder for temporary files that no other run of the tests has at the same time.
#pragma once

#include <filesystem>
#include <string>

#ifdef _WIN32
#include <process.h>
#else
#include <unistd.h>
#endif

inline std::filesystem::path OwnPlace(const std::string& name) {
#ifdef _WIN32
    const int run = _getpid();
#else
    const int run = getpid();
#endif
    return std::filesystem::temp_directory_path() / (name + "-" + std::to_string(run));
}
