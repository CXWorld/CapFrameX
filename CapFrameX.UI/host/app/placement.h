#pragma once

#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

#include "rules.h"

// Where the user left the window of each mode, on each display ("Remember size and position", UI plan 4a and 6.2). Needs no browser.
namespace cx::host {

struct Area {
    int x, y, width, height;
    bool operator==(const Area&) const = default;
};

struct Place {
    Mode mode = Mode::Full;
    // The display's own number, as the browser gives it, and the window on it: from the corner of what the taskbar leaves, so it holds where displays are
    // put together anew. As it is when it is not maximised.
    std::int64_t display = 0;
    Area area{};
    bool maximised = false;
    bool operator==(const Place&) const = default;
};

class Placements {
public:
    // Nothing of a file that is none; of one with a damaged line, the others.
    static Placements Read(std::string_view text);
    std::string Write() const;

    static Placements Load(const std::filesystem::path& file);
    // By a file beside it, so there is a whole one at any time.
    bool Save(const std::filesystem::path& file) const;

    // The newest first; one for a mode on a display.
    void Keep(const Place& place);

    // The newest place of a mode on one of these displays.
    std::optional<Place> Find(Mode mode, const std::vector<std::int64_t>& displays) const;

    // The mode the window was in last, for a start that names none.
    Mode mode = Mode::Full;
    // The user's setting. Off, places are kept all the same and not used: it may be switched on again.
    bool remember = true;

private:
    std::vector<Place> places_;
};

// The window on a display with this room, as a whole and within the sizes of its mode.
Area Fit(const Place& place, Area room);

// A window of this size in the middle of it.
Area Middle(Size size, Mode mode, Area room);

}  // namespace cx::host
