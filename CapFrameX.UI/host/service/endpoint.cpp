#include "endpoint.h"

#include <algorithm>
#include <charconv>
#include <fstream>
#include <utility>

namespace cx::service {
namespace {

// More than either file ever has. A longer one is cut one character later, which makes it no port and no token.
constexpr std::size_t kLongest = 256;
constexpr std::size_t kShortestToken = 20;

std::string_view Trim(std::string_view text) {
    constexpr std::string_view blank = " \t\r\n";
    const auto first = text.find_first_not_of(blank);
    return first == std::string_view::npos ? std::string_view() : text.substr(first, text.find_last_not_of(blank) - first + 1);
}

std::optional<std::string> ReadShort(const std::filesystem::path& path) {
    std::ifstream file(path, std::ios::binary);
    if (!file) return std::nullopt;
    std::string text(kLongest + 1, '\0');
    file.read(text.data(), static_cast<std::streamsize>(text.size()));
    text.resize(static_cast<std::size_t>(file.gcount()));
    return text;
}

}  // namespace

std::optional<Token> Token::Parse(std::string_view text) {
    text = Trim(text);
    const auto allowed = [](char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_'; };
    if (text.size() < kShortestToken || text.size() > kLongest || !std::all_of(text.begin(), text.end(), allowed)) return std::nullopt;
    return Token(std::string(text));
}

std::optional<std::uint16_t> ParsePort(std::string_view text) {
    text = Trim(text);
    std::uint16_t port = 0;
    const auto [end, error] = std::from_chars(text.data(), text.data() + text.size(), port);
    if (error != std::errc() || end != text.data() + text.size() || port == 0) return std::nullopt;
    return port;
}

std::optional<Work> ParseWork(std::string_view text) {
    text = Trim(text);
    // The names are those of ServiceStep; a test compares them.
    constexpr std::pair<std::string_view, Step> steps[] = {{"copying ", Step::Copying}, {"changing ", Step::Changing}, {"needs ", Step::Needs}};
    for (const auto& [name, step] : steps) {
        if (!text.starts_with(name)) continue;
        text.remove_prefix(name.size());
        std::uint32_t number = 0;
        const auto [end, error] = std::from_chars(text.data(), text.data() + text.size(), number);
        if (error == std::errc() && end == text.data() + text.size()) return Work{step, number};
    }
    return std::nullopt;
}

std::optional<Work> RuntimeFolder::Working() {
    const auto text = ReadShort(folder_ / "service.progress");
    return text ? ParseWork(*text) : std::nullopt;
}

bool RuntimeFolder::WasExited() const {
    std::error_code error;
    const auto left = std::filesystem::last_write_time(folder_ / "service.exit", error);
    if (error) return false;
    // One that the service before this one left, and this one could not remove, is older than its port: or no window would stay open.
    const auto began = std::filesystem::last_write_time(folder_ / "service.port", error);
    return error || left >= began;
}

std::optional<Endpoint> RuntimeFolder::Read() {
    // The names are those of ServiceEndpointFile and SessionTokenStore; a test compares them.
    const auto port = ReadShort(folder_ / "service.port");
    const auto token = ReadShort(folder_ / "service.token");
    if (!port || !token) return std::nullopt;
    const auto number = ParsePort(*port);
    auto secret = Token::Parse(*token);
    if (!number || !secret) return std::nullopt;
    return Endpoint{*number, std::move(*secret)};
}

}  // namespace cx::service
