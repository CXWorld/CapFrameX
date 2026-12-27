#pragma once

#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

// What the desktop program lets a page do and be, as far as no browser is needed to decide it (UI plan 6.2a, "Security").
namespace cx::host {

// The one page there is.
inline constexpr char kScheme[] = "app";
inline constexpr char kDomain[] = "capframex";
inline constexpr char kOrigin[] = "app://capframex";
inline constexpr char kHome[] = "app://capframex/";
inline constexpr char kStart[] = "app://capframex/host/start.html";

// Whether an address is one of the page itself.
bool IsOwnPage(std::string_view address);

// Whether the page may load something from there: its own files, what it made itself, and the service.
bool MayLoad(std::string_view address, std::uint16_t servicePort);

// The address of the web the system's browser may be given for a link: one of a short list, exactly as it is written there, or nothing. What the
// page asks for only chooses: a script in it could put the service's token behind any address, and into the path of our own as well.
std::optional<std::string_view> ExternalLink(std::string_view address);

// Whether a text is the id of a record, as the service writes one: it goes into a path of the service's API.
bool IsRecordId(std::string_view text);

// The folders of CapFrameX the page may have shown, by name: which ones they are, only the service says.
enum class Folder { Captures, Configuration, Data, Logs };
std::optional<Folder> ParseFolder(std::string_view name);

// The ending of a file the page may offer to save, by the name it gives it: those it makes, and nothing Windows would run. Nothing for another one, or for a
// name that is more than a name.
std::optional<std::string_view> SavableAs(std::string_view name);

// The file the program was started with, if that is one the page opens: by a double click, by "Open with" or in a terminal, from whose folder a short name
// counts. By its ending, which is all there is to say before it is read. Switches are none, and of several files it is the first.
std::optional<std::filesystem::path> FileAmong(const std::vector<std::filesystem::path>& arguments, const std::filesystem::path& from);

// The most of such a file that is read; the service takes no more.
inline constexpr std::uintmax_t kLargestOpened = 256ull * 1024 * 1024;

// What the user is asked to choose a folder for.
enum class Purpose { Captures, Import };
std::optional<Purpose> ParsePurpose(std::string_view name);

// A file of the page and what it is.
struct PageFile {
    std::filesystem::path path;
    std::string_view type;
};

// The file for the path of an address, below `root` and nowhere else. A path without an ending is a view of the application, which
// its index.html draws. Nothing where there is no such file, or the path is none.
std::optional<PageFile> FindPageFile(const std::filesystem::path& root, std::string_view path);

// The headers every answer has.
std::string ContentSecurityPolicy(std::uint16_t servicePort);

// The script that runs before those of the page: where the service answers, and what the window is (window.__CX__).
std::string ConfigScript(std::uint16_t servicePort, std::string_view token, std::string_view mode);

// The application's page with that script in the first place.
std::string WithConfig(std::string_view index);

enum class Mode { Full, Capture, Overlay };
// The mode a start names; nothing for any other word.
std::optional<Mode> ParseMode(std::string_view name);
std::string_view NameOf(Mode mode);

struct Size {
    int width;
    int height;
    bool operator==(const Size&) const = default;
};
// What a mode's window begins with, and the smallest the user can make it (UI plan 4a).
Size DefaultSize(Mode mode);
Size SmallestSize(Mode mode);
// What the page may ask for: within the smallest and the screen.
Size Limit(Size wanted, Mode mode, Size screen);

}  // namespace cx::host
