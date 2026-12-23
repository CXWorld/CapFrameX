#include "rules.h"

#include <algorithm>
#include <array>
#include <utility>

namespace cx::host {
namespace {

std::string Service(std::uint16_t port, std::string_view scheme) { return std::string(scheme) + "://127.0.0.1:" + std::to_string(port); }

bool Within(std::string_view address, std::string_view origin) {
    // The origin itself, or it with a path behind it: "app://capframex.evil/" is another one.
    return address.starts_with(origin) && (address.size() == origin.size() || address[origin.size()] == '/' || address[origin.size()] == '?' || address[origin.size()] == '#');
}

bool Plain(std::string_view part) {
    // No drive, no stream of a file, no separator of Windows, nothing that is not to be seen. No dot at the end, which Windows would leave
    // out: that is also every way up.
    return !part.empty() && std::none_of(part.begin(), part.end(), [](char c) {
        return c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || static_cast<unsigned char>(c) < 0x20 || static_cast<unsigned char>(c) > 0x7e;
    }) && part.back() != '.' && part.back() != ' ';
}

constexpr std::array<std::pair<std::string_view, std::string_view>, 10> kTypes{{
    {".html", "text/html"}, {".js", "text/javascript"}, {".css", "text/css"}, {".svg", "image/svg+xml"}, {".ico", "image/x-icon"},
    {".json", "application/json"}, {".woff2", "font/woff2"}, {".png", "image/png"}, {".webp", "image/webp"}, {".txt", "text/plain"},
}};

}  // namespace

bool IsOwnPage(std::string_view address) { return Within(address, kOrigin); }

bool MayLoad(std::string_view address, std::uint16_t servicePort) {
    return IsOwnPage(address) || address.starts_with("data:") || (address.starts_with("blob:") && IsOwnPage(address.substr(5))) ||
           (servicePort != 0 && (Within(address, Service(servicePort, "http")) || Within(address, Service(servicePort, "ws"))));
}

bool IsExternalLink(std::string_view address) {
    constexpr std::string_view https = "https://";
    constexpr std::size_t longest = 2048;
    if (!address.starts_with(https) || address.size() > longest) return false;
    const auto host = address.substr(https.size(), address.find_first_of("/?#", https.size()) - https.size());
    return !host.empty() && host.find('@') == std::string_view::npos && std::all_of(address.begin(), address.end(), [](char c) {
        return c > 0x20 && c < 0x7f && c != '"' && c != '\'' && c != '`' && c != '\\' && c != '<' && c != '>' && c != '^' && c != '|' && c != '{' && c != '}';
    });
}

std::optional<PageFile> FindPageFile(const std::filesystem::path& root, std::string_view path) {
    if (!path.starts_with('/')) return std::nullopt;
    std::filesystem::path file = root;
    std::string_view last;
    for (path.remove_prefix(1); !path.empty();) {
        const auto end = std::min(path.find('/'), path.size());
        last = path.substr(0, end);
        if (!Plain(last)) return std::nullopt;
        file /= std::string(last);
        path.remove_prefix(std::min(end + 1, path.size()));
    }

    const auto dot = last.rfind('.');
    if (dot == std::string_view::npos) {
        file = root / "index.html";
        last = "index.html";
    }
    const auto ending = last.substr(last.rfind('.'));
    const auto type = std::find_if(kTypes.begin(), kTypes.end(), [&](const auto& known) { return known.first == ending; });
    std::error_code error;
    if (type == kTypes.end() || !std::filesystem::is_regular_file(file, error)) return std::nullopt;
    return PageFile{file, type->second};
}

std::string ContentSecurityPolicy(std::uint16_t servicePort) {
    std::string policy = "default-src 'self'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-src 'none'; base-uri 'self'; form-action 'none'; connect-src 'self'";
    // A picture the page made is fetched again to be saved.
    policy += " blob:";
    if (servicePort != 0) policy += " " + Service(servicePort, "http") + " " + Service(servicePort, "ws");
    return policy;
}

std::string ConfigScript(std::uint16_t servicePort, std::string_view token, std::string_view mode) {
    // The token has letters, digits, '-' and '_' only (cx::service::Token), the mode is one of three words.
    return "window.__CX__=Object.freeze({apiBaseUrl:\"" + Service(servicePort, "http") + "\",token:\"" + std::string(token) + "\",mode:" + (mode.empty() ? "undefined" : "\"" + std::string(mode) + "\"") +
           ",desktop:Object.freeze({desktop:\"windows\",titleBar:\"custom\"})});\n";
}

std::string WithConfig(std::string_view index) {
    constexpr std::string_view head = "<head>";
    const auto place = index.find(head);
    if (place == std::string_view::npos) return std::string(index);
    std::string page(index);
    return page.insert(place + head.size(), "<script src=\"/host/config.js\"></script>");
}

std::optional<Mode> ParseMode(std::string_view name) {
    for (const auto mode : {Mode::Full, Mode::Capture, Mode::Overlay})
        if (name == NameOf(mode)) return mode;
    return std::nullopt;
}

std::string_view NameOf(Mode mode) {
    switch (mode) {
        case Mode::Full: return "full";
        case Mode::Capture: return "capture";
        case Mode::Overlay: return "overlay";
    }
    return "full";
}

Size DefaultSize(Mode mode) {
    switch (mode) {
        case Mode::Full: return {1280, 800};
        case Mode::Capture: return {420, 640};
        case Mode::Overlay: return {480, 640};
    }
    return {1280, 800};
}

Size SmallestSize(Mode mode) { return mode == Mode::Full ? Size{1024, 640} : Size{360, 480}; }

Size Limit(Size wanted, Mode mode, Size screen) {
    const auto least = SmallestSize(mode);
    // A screen smaller than the smallest window gets the smallest all the same: the page is laid out down to it.
    return {std::clamp(wanted.width, least.width, std::max(least.width, screen.width)), std::clamp(wanted.height, least.height, std::max(least.height, screen.height))};
}

}  // namespace cx::host
