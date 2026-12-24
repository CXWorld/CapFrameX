// Reads a source file of the service.
#pragma once

#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>

inline std::string Source(const std::string& file) {
    // Without its "..": Windows takes no path of more than 260 characters.
    std::ifstream stream(std::filesystem::path(std::string(CX_SERVICE_CORE) + "/" + file).lexically_normal());
    std::stringstream text;
    text << stream.rdbuf();
    return text.str();
}
