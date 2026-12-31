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

// The website, its support page and the source, as CapFrameX 1.9 links them, and the two download pages the updates page names (updates-page.ts). In the way
// Chromium writes them, with the slash behind a host.
constexpr std::array<std::string_view, 5> kLinks{"https://www.capframex.com/", "https://www.capframex.com/support", "https://github.com/CXWorld/CapFrameX",
                                                 "https://www.capframex.com/download", "https://github.com/CXWorld/CapFrameX/releases/latest"};

}  // namespace

bool IsOwnPage(std::string_view address) { return Within(address, kOrigin); }

bool MayLoad(std::string_view address, std::uint16_t servicePort) {
    return IsOwnPage(address) || address.starts_with("data:") || (address.starts_with("blob:") && IsOwnPage(address.substr(5))) ||
           (servicePort != 0 && (Within(address, Service(servicePort, "http")) || Within(address, Service(servicePort, "ws"))));
}

std::optional<std::string_view> ExternalLink(std::string_view address) {
    const auto link = std::find(kLinks.begin(), kLinks.end(), address);
    return link == kLinks.end() ? std::nullopt : std::optional(*link);
}

bool IsRecordId(std::string_view text) {
    constexpr std::string_view form = "00000000-0000-0000-0000-000000000000";
    return text.size() == form.size() && std::equal(text.begin(), text.end(), form.begin(), [](char c, char as) {
        return as == '-' ? c == '-' : (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    });
}

std::optional<Folder> ParseFolder(std::string_view name) {
    if (name == "captures") return Folder::Captures;
    if (name == "configuration") return Folder::Configuration;
    if (name == "data") return Folder::Data;
    if (name == "logs") return Folder::Logs;
    return std::nullopt;
}

std::optional<std::string_view> SavableAs(std::string_view name) {
    if (name.empty() || name.size() > 200 || name.front() == '.' || name.front() == ' ') return std::nullopt;
    if (std::any_of(name.begin(), name.end(), [](char c) { return (c >= 0 && c < ' ') || std::string_view("/\\:*?\"<>|\x7f").find(c) != std::string_view::npos; })) return std::nullopt;
    for (const std::string_view ending : {"capframex", "csv", "json", "png", "zip"})
        if (name.size() > ending.size() + 1 && name.ends_with(ending) && name[name.size() - ending.size() - 1] == '.') return ending;
    return std::nullopt;
}

std::optional<std::filesystem::path> FileAmong(const std::vector<std::filesystem::path>& arguments, const std::filesystem::path& from) {
    for (const auto& argument : arguments) {
        const auto text = argument.u8string();
        if (text.empty() || text.starts_with(u8"-")) continue;
        auto ending = argument.extension().u8string();
        // Letters of these endings only, whatever the language of the system.
        std::transform(ending.begin(), ending.end(), ending.begin(), [](char8_t c) { return c >= u8'A' && c <= u8'Z' ? static_cast<char8_t>(c - u8'A' + u8'a') : c; });
        if (ending != u8".capframex" && ending != u8".zip" && ending != u8".json") continue;
        const auto file = argument.is_absolute() ? argument : from / argument;
        if (file.is_absolute()) return file.lexically_normal();
    }
    return std::nullopt;
}

std::optional<Purpose> ParsePurpose(std::string_view name) {
    if (name == "captures") return Purpose::Captures;
    if (name == "import") return Purpose::Import;
    return std::nullopt;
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
