#include "placement.h"

#include <algorithm>
#include <charconv>
#include <fstream>
#include <iterator>

namespace cx::host {
namespace {

// Three modes on more displays than anybody has.
constexpr std::size_t kMost = 24;
constexpr std::size_t kLongest = 8192;
constexpr std::string_view kFirst = "capframex-window 1";
// No screen is as large, and sums of these stay numbers.
constexpr int kFar = 100000;

std::string_view Next(std::string_view& text, char until) {
    const auto end = text.find(until);
    const auto part = text.substr(0, end);
    text.remove_prefix(end == std::string_view::npos ? text.size() : end + 1);
    return part;
}

template <typename Number>
bool Take(std::string_view& line, Number& number) {
    const auto word = Next(line, ' ');
    const auto [end, error] = std::from_chars(word.data(), word.data() + word.size(), number);
    return error == std::errc() && end == word.data() + word.size() && !word.empty();
}

std::optional<Place> ParsePlace(std::string_view line) {
    Place place;
    const auto mode = ParseMode(Next(line, ' '));
    int maximised = 0;
    auto& [x, y, width, height] = place.area;
    if (!mode || !Take(line, place.display) || !Take(line, x) || !Take(line, y) || !Take(line, width) || !Take(line, height) || !Take(line, maximised) || !line.empty()) return std::nullopt;
    if (std::abs(x) > kFar || std::abs(y) > kFar || width < 1 || width > kFar || height < 1 || height > kFar || (maximised != 0 && maximised != 1)) return std::nullopt;
    place.mode = *mode;
    place.maximised = maximised == 1;
    return place;
}

}  // namespace

Placements Placements::Read(std::string_view text) {
    Placements found;
    if (Next(text, '\n') != kFirst) return found;
    while (!text.empty()) {
        auto line = Next(text, '\n');
        const auto what = Next(line, ' ');
        if (what == "mode") found.mode = ParseMode(line).value_or(found.mode);
        else if (what == "remember") found.remember = line != "0";
        else if (what == "place" && found.places_.size() < kMost)
            if (const auto place = ParsePlace(line)) found.places_.push_back(*place);
    }
    return found;
}

std::string Placements::Write() const {
    std::string text(kFirst);
    text += "\nmode " + std::string(NameOf(mode)) + "\nremember " + (remember ? "1" : "0") + "\n";
    for (const auto& [of, display, area, maximised] : places_) {
        text += "place " + std::string(NameOf(of)) + " " + std::to_string(display);
        for (const int number : {area.x, area.y, area.width, area.height, maximised ? 1 : 0}) text += " " + std::to_string(number);
        text += "\n";
    }
    return text;
}

Placements Placements::Load(const std::filesystem::path& file) {
    std::ifstream stream(file, std::ios::binary);
    std::string text(std::istreambuf_iterator<char>(stream), {});
    return text.size() > kLongest ? Placements{} : Read(text);
}

bool Placements::Save(const std::filesystem::path& file) const {
    auto beside = file;
    beside += ".new";
    std::error_code error;
    {
        std::ofstream stream(beside, std::ios::binary | std::ios::trunc);
        stream << Write();
        stream.flush();
        if (!stream) return false;
    }
    std::filesystem::rename(beside, file, error);
    return !error;
}

void Placements::Keep(const Place& place) {
    std::erase_if(places_, [&](const Place& known) { return known.mode == place.mode && known.display == place.display; });
    places_.insert(places_.begin(), place);
    if (places_.size() > kMost) places_.resize(kMost);
}

std::optional<Place> Placements::Find(Mode wanted, const std::vector<std::int64_t>& displays) const {
    const auto place = std::find_if(places_.begin(), places_.end(), [&](const Place& known) { return known.mode == wanted && std::find(displays.begin(), displays.end(), known.display) != displays.end(); });
    return place == places_.end() ? std::nullopt : std::optional(*place);
}

Area Fit(const Place& place, Area room) {
    const auto size = Limit({place.area.width, place.area.height}, place.mode, {room.width, room.height});
    return {room.x + std::clamp(place.area.x, 0, std::max(0, room.width - size.width)), room.y + std::clamp(place.area.y, 0, std::max(0, room.height - size.height)), size.width, size.height};
}

Area Middle(Size wanted, Mode mode, Area room) {
    const auto size = Limit(wanted, mode, {room.width, room.height});
    return {room.x + std::max(0, (room.width - size.width) / 2), room.y + std::max(0, (room.height - size.height) / 2), size.width, size.height};
}

}  // namespace cx::host
