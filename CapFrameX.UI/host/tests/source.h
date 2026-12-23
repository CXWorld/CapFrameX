// Reads a source file of the service.
#pragma once

#include <fstream>
#include <sstream>
#include <string>

inline std::string Source(const std::string& file) {
    std::ifstream stream(std::string(CX_SERVICE_CORE) + "/" + file);
    std::stringstream text;
    text << stream.rdbuf();
    return text.str();
}
