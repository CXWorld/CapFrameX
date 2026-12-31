// What the window lets the page do, load and open.
#include <filesystem>
#include <fstream>
#include <string>

#include "check.h"
#include "folder.h"
#include "rules.h"
#include "service_link.h"
#include "start_page.h"

using namespace cx::host;

int main() {
    for (const char* own : {"app://capframex", "app://capframex/", "app://capframex/capture?x=1", "app://capframex#a"}) CHECK_FOR(own, IsOwnPage(own));
    for (const char* other : {"", "app://capframex.evil/", "app://capframex:80/", "app://evil/", "app://", "https://capframex/", "file:///C:/x", "about:blank", "javascript:alert(1)", " app://capframex/"}) CHECK_FOR(other, !IsOwnPage(other));

    for (const char* good : {"app://capframex/main.js", "data:image/png;base64,AA", "blob:app://capframex/1-2", "http://127.0.0.1:17337/api/health", "ws://127.0.0.1:17337/api/stream"}) CHECK_FOR(good, MayLoad(good, 17337));
    for (const char* bad : {"http://127.0.0.1:173370/", "http://127.0.0.1:1733/", "http://127.0.0.1/", "http://127.0.0.1:17337.evil/", "http://localhost:17337/", "https://example.com/", "blob:https://example.com/1", "file:///C:/x", "ws://example.com/", "http://127.0.0.1:17337@evil/"})
        CHECK_FOR(bad, !MayLoad(bad, 17337));
    // Before there is a service nobody may be asked.
    CHECK(!MayLoad("http://127.0.0.1:0/", 0) && !MayLoad("http://127.0.0.1:17337/", 0));

    for (const char* good : {"https://www.capframex.com/", "https://www.capframex.com/support", "https://github.com/CXWorld/CapFrameX", "https://www.capframex.com/download",
                             "https://github.com/CXWorld/CapFrameX/releases/latest"})
        CHECK_FOR(good, ExternalLink(good) == good);
    // Nothing the page has put together, not even around an address of the list.
    for (const char* bad : {"https://www.capframex.com/?x=token", "https://www.capframex.com/#token", "https://www.capframex.com/token", "https://www.capframex.com/support/token", "https://www.capframex.com/support?token",
                            "https://token.capframex.com/", "https://www.capframex.com.evil/", "https://www.capframex.com:444/", "https://token@www.capframex.com/", "https://github.com/CXWorld/CapFrameX/issues/new?body=token",
                            "https://www.capframex.com/download/token", "https://www.capframex.com/download?token", "https://github.com/CXWorld/CapFrameX/releases/latest?token", "https://github.com/CXWorld/CapFrameX/releases/token",
                            "https://github.com/", "https://example.com/", "http://www.capframex.com/", "https://www.capframex.com", "HTTPS://WWW.CAPFRAMEX.COM/", " https://www.capframex.com/", "https://www.capframex.com/ ",
                            "https://", "https://www.capframex.co", "file:///C:/Windows/System32/calc.exe", "ms-settings:", "mailto:a@b", "javascript:1", "C:\\x.exe", ""})
        CHECK_FOR(bad, !ExternalLink(bad));
    CHECK(!ExternalLink(std::string_view("https://www.capframex.com/\0token", 32)));

    const auto root = OwnPlace("cx-rules-test");
    std::filesystem::remove_all(root);
    std::filesystem::create_directories(root / "ui" / "media");
    for (const char* file : {"secret.html", "ui/index.html", "ui/main-1.js", "ui/media/a.woff2", "ui/tool.exe"}) std::ofstream(root / file) << file;
    const auto ui = root / "ui";
    const auto finds = [&](const char* path, const char* file, std::string_view type) { const auto found = FindPageFile(ui, path); return found && found->path == ui / file && found->type == type; };
    CHECK(finds("/", "index.html", "text/html") && finds("/index.html", "index.html", "text/html") && finds("/capture", "index.html", "text/html") && finds("/overlay/edit/", "index.html", "text/html"));
    CHECK(finds("/main-1.js", "main-1.js", "text/javascript") && finds("/media/a.woff2", "media/a.woff2", "font/woff2"));
    // A file that is not there is no view: its caller expects a script and would get a page.
    for (const char* bad : {"", "main-1.js", "/main-2.js", "/../secret.html", "/media/../../secret.html", "/..\\secret.html", "/%2e%2e/secret.html", "/media/..%2f..%2fsecret.html", "/C:/Windows/win.ini", "/tool.exe",
                            "/index.html::$DATA", "/index.html.", "/index.html ", "//index.html", "/media//a.woff2", "/a\nb", "/\xc3\xa4.js"})
        CHECK_FOR(bad, !FindPageFile(ui, bad));
    // A stream behind a file, which a disk of Windows can have and nobody sees.
    std::ofstream(ui / "index.html:hidden.js") << "1";
    CHECK(!FindPageFile(ui, "/index.html:hidden.js"));
    std::filesystem::remove_all(root);

    const auto policy = ContentSecurityPolicy(17337);
    CHECK(policy.find("connect-src 'self' blob: http://127.0.0.1:17337 ws://127.0.0.1:17337") != std::string::npos && policy.find("default-src 'self';") == 0);
    CHECK(policy.find("frame-src 'none'") != std::string::npos && policy.find("object-src 'none'") != std::string::npos);
    CHECK(policy.find("unsafe-eval") == std::string::npos && policy.find("script-src") == std::string::npos && policy.find('*') == std::string::npos);
    CHECK(ContentSecurityPolicy(0).find("127.0.0.1") == std::string::npos);

    CHECK(ConfigScript(17337, "abc-_9", "capture") == "window.__CX__=Object.freeze({apiBaseUrl:\"http://127.0.0.1:17337\",token:\"abc-_9\",mode:\"capture\",desktop:Object.freeze({desktop:\"windows\",titleBar:\"custom\"})});\n");
    CHECK(ConfigScript(1, "t", "").find("mode:undefined") != std::string::npos);
    CHECK(WithConfig("<html><head><script src=\"main.js\">") == "<html><head><script src=\"/host/config.js\"></script><script src=\"main.js\">");

    CHECK(ParseMode("full") == Mode::Full && ParseMode("capture") == Mode::Capture && ParseMode("overlay") == Mode::Overlay && !ParseMode("Full") && !ParseMode("") && !ParseMode("x"));
    CHECK(SmallestSize(Mode::Full) == (Size{1024, 640}));
    CHECK(Limit({800, 600}, Mode::Full, {1920, 1080}) == (Size{1024, 640}) && Limit({9000, 9000}, Mode::Full, {1920, 1080}) == (Size{1920, 1080}));
    CHECK(Limit({-5, 0}, Mode::Capture, {1920, 1080}) == SmallestSize(Mode::Capture) && Limit({1280, 800}, Mode::Full, {800, 600}) == (Size{1024, 640}));

    // Every failure has its words, and every repair a button, or words for what the program cannot do itself.
    const std::string_view page = kStartJs;
    for (int number = 0; number <= static_cast<int>(cx::service::Problem::NoAnswer); ++number) {
        const auto problem = static_cast<cx::service::Problem>(number);
        const std::string name(cx::service::NameOf(problem));
        const auto begin = page.find("\n  " + name + ": ['");
        CHECK_FOR(name.c_str(), begin != std::string_view::npos);
        const auto words = page.substr(std::min(begin + 1, page.size()), page.find('\n', begin + 1) - begin);
        const auto repair = cx::service::RepairFor(problem);
        if (repair == cx::service::Repair::RepairInstallation) CHECK_FOR(name.c_str(), words.find("nstall ") != std::string_view::npos && words.find("again over this one") != std::string_view::npos);
        else if (repair == cx::service::Repair::Retry) CHECK_FOR(name.c_str(), words.find("Try again") != std::string_view::npos);
        else CHECK_FOR(name.c_str(), page.substr(page.find("const repairs"), 200).find(std::string(cx::service::NameOf(repair)) + ": '") != std::string_view::npos);
    }

    CHECK(IsRecordId("0f8fad5b-d9cb-469f-a165-70867728950e") && IsRecordId("0F8FAD5B-D9CB-469F-A165-70867728950E"));
    for (const char* bad : {"", "record-1", "0f8fad5b-d9cb-469f-a165-70867728950", "0f8fad5b-d9cb-469f-a165-70867728950ee", "0f8fad5bd9cb469fa16570867728950e0000", "{f8fad5b-d9cb-469f-a165-70867728950}", "../../../api/app/shutdown/0000000000", "0f8fad5b-d9cb-469f-a165-70867728950\r", "0f8fad5b/d9cb/469f/a165/70867728950e"})
        CHECK_FOR(bad, !IsRecordId(bad));
    CHECK(ParseFolder("captures") == Folder::Captures && ParseFolder("logs") == Folder::Logs && ParseFolder("data") == Folder::Data && ParseFolder("configuration") == Folder::Configuration);
    CHECK(SavableAs("capframex-report_2026-12-08_1530.csv") == "csv" && SavableAs("a.json") == "json" && SavableAs("F\xc3\xbcr dich.capframex") == "capframex" && SavableAs("CapFrameX-captures-2026-12-25T160000.zip") == "zip" && SavableAs("Kingdom Come_ Deliverance II.png") == "png" && SavableAs("\xc3\xa4.csv") == "csv");
    for (const char* bad : {"", ".csv", "a", "csv", "acsv", "a.exe", "a.csv.exe", "a.csv ", "a.csv.", "a.CSV.lnk", "a.bat", "a.html", "a.zip.exe", "..\\a.csv", "../a.csv", "C:a.csv", "C:\\a.csv", "a.csv:b.png", "a\n.csv", "a|b.csv", " a.csv"}) CHECK_FOR(bad, !SavableAs(bad));
    CHECK(!SavableAs(std::string(300, 'a') + ".csv"));
    {
        const auto here = std::filesystem::temp_directory_path();
        const auto there = here / "a folder";
        const auto among = [&](std::vector<std::filesystem::path> arguments) { return FileAmong(arguments, here); };
        CHECK(among({there / "x.capframex"}) == there / "x.capframex" && among({there / u8"F\u00fcr dich.CapFrameX"}) == there / u8"F\u00fcr dich.CapFrameX");
        CHECK(among({"--mode=capture", "", "read me.txt", there / "b.zip", there / "c.json"}) == there / "b.zip");
        CHECK(among({"x.json"}) == here / "x.json" && among({std::filesystem::path("a folder") / ".." / "x.json"}) == here / "x.json");
        for (const char* bad : {"", "x", "x.exe", ".capframex", "x.capframex.exe", "--open=x.json", "-x.json", "json"}) CHECK_FOR(bad, !among({bad}));
        CHECK(!FileAmong({"x.json"}, {}) && !FileAmong({}, here));
#ifdef _WIN32
        CHECK(!among({"C:x.json"}) || among({"C:x.json"})->is_absolute());
#endif
    }
    CHECK(ParsePurpose("captures") == Purpose::Captures && ParsePurpose("import") == Purpose::Import);
    for (const char* bad : {"", "Captures", "logs ", "C:\\Windows", "..", "file:///C:/"}) CHECK_FOR(bad, !ParseFolder(bad) && !ParsePurpose(bad));
    return failures ? 1 : 0;
}
