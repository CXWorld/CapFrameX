// Where a window was, kept and found again.
#include <filesystem>
#include <fstream>
#include <string>

#include "check.h"
#include "placement.h"

using namespace cx::host;

int main() {
    Placements kept;
    CHECK(kept.mode == Mode::Full && kept.remember && !kept.Find(Mode::Full, {1, 2}));
    const Place full{Mode::Full, 1, {10, 20, 1300, 900}, true}, capture{Mode::Capture, 1, {5, 6, 420, 640}, false}, other{Mode::Full, -7, {0, 0, 1024, 640}, false};
    kept.Keep(full);
    kept.Keep(capture);
    kept.Keep(other);
    // The newest of the displays that are there, and each mode its own.
    CHECK(kept.Find(Mode::Full, {1, -7}) == other && kept.Find(Mode::Full, {1}) == full && kept.Find(Mode::Capture, {-7, 1}) == capture);
    CHECK(!kept.Find(Mode::Full, {3}) && !kept.Find(Mode::Full, {}) && !kept.Find(Mode::Overlay, {1, -7}));
    // One for a mode on a display.
    const Place moved{Mode::Full, 1, {50, 60, 1280, 800}, false};
    kept.Keep(moved);
    CHECK(kept.Find(Mode::Full, {1, -7}) == moved && kept.Find(Mode::Full, {-7}) == other);

    kept.mode = Mode::Capture;
    kept.remember = false;
    const auto text = kept.Write();
    const auto again = Placements::Read(text);
    CHECK(again.Write() == text && again.mode == Mode::Capture && !again.remember && again.Find(Mode::Full, {-7}) == other);

    // Not our file, or one from later: as if there were none.
    for (const char* bad : {"", "\n", "place full 1 0 0 1280 800 0\n", "capframex-window 2\nplace full 1 0 0 1280 800 0\n", "{\"mode\":\"capture\"}"}) CHECK_FOR(bad, Placements::Read(bad).Write() == Placements().Write());
    // A damaged line costs nothing but itself.
    for (const char* bad : {"place", "place full", "place full 1 0 0 1280 800", "place full 1 0 0 1280 800 2", "place full 1 0 0 1280 800 0 1", "place kiosk 1 0 0 1280 800 0", "place full x 0 0 1280 800 0", "place full 1 0 0 -5 800 0",
                            "place full 1 0 0 1280 99999999999 0", "place full 1 0 0 1280 200000 0", "place full 1  0 0 1280 800 0", "place full 1 0 0 1280 800 0\r", "mode kiosk", "what 1"}) {
        const auto read = Placements::Read("capframex-window 1\n" + std::string(bad) + "\nplace overlay 4 1 2 480 640 1\n");
        CHECK_FOR(bad, !read.Find(Mode::Full, {1}) && read.Find(Mode::Overlay, {4}) && read.mode == Mode::Full);
    }
    // It does not grow for ever.
    Placements many;
    for (int i = 0; i < 100; ++i) many.Keep({Mode::Full, i, {0, 0, 1280, 800}, false});
    CHECK(many.Find(Mode::Full, {99}) && !many.Find(Mode::Full, {0}) && Placements::Read(many.Write()).Write() == many.Write());

    const auto file = std::filesystem::temp_directory_path() / "cx-placement-test.txt";
    CHECK(kept.Save(file) && kept.Save(file) && Placements::Load(file).Write() == text);
    std::ofstream(file, std::ios::binary) << std::string(10000, 'x');
    CHECK(Placements::Load(file).Write() == Placements().Write());
    std::filesystem::remove(file);
    CHECK(Placements::Load(file).Write() == Placements().Write() && !kept.Save(std::filesystem::temp_directory_path() / "cx-no-such-folder" / "file"));

    const Area room{100, 50, 1536, 912};
    CHECK((Fit(moved, room) == Area{150, 110, 1280, 800}));
    // From a larger display, and from one that ended elsewhere: as a whole on this one.
    CHECK((Fit({Mode::Full, 1, {4000, -30, 1280, 800}, false}, room) == Area{356, 50, 1280, 800}));
    CHECK((Fit({Mode::Full, 1, {0, 0, 3000, 2000}, false}, room) == Area{100, 50, 1536, 912}));
    CHECK((Fit({Mode::Full, 1, {0, 0, 100, 100}, false}, room) == Area{100, 50, 1024, 640}));
    // Smaller than the smallest window: from its corner on.
    CHECK((Fit({Mode::Full, 1, {200, 200, 1280, 800}, false}, {0, 0, 800, 600}) == Area{0, 0, 1024, 640}));
    CHECK((Middle({1280, 800}, Mode::Full, room) == Area{228, 106, 1280, 800}));

    if (failures == 0) std::puts("placement: all of it holds");
    return failures == 0 ? 0 : 1;
}
