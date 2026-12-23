// What the window lets the page do, load and open.
#include <filesystem>
#include <fstream>
#include <string>

#include "check.h"
#include "rules.h"

using namespace cx::host;

int main() {
    for (const char* own : {"app://capframex", "app://capframex/", "app://capframex/capture?x=1", "app://capframex#a"}) CHECK_FOR(own, IsOwnPage(own));
    for (const char* other : {"", "app://capframex.evil/", "app://capframex:80/", "app://evil/", "app://", "https://capframex/", "file:///C:/x", "about:blank", "javascript:alert(1)", " app://capframex/"}) CHECK_FOR(other, !IsOwnPage(other));

    for (const char* good : {"app://capframex/main.js", "data:image/png;base64,AA", "blob:app://capframex/1-2", "http://127.0.0.1:17337/api/health", "ws://127.0.0.1:17337/api/stream"}) CHECK_FOR(good, MayLoad(good, 17337));
    for (const char* bad : {"http://127.0.0.1:173370/", "http://127.0.0.1:1733/", "http://127.0.0.1/", "http://127.0.0.1:17337.evil/", "http://localhost:17337/", "https://example.com/", "blob:https://example.com/1", "file:///C:/x", "ws://example.com/", "http://127.0.0.1:17337@evil/"})
        CHECK_FOR(bad, !MayLoad(bad, 17337));
    // Before there is a service nobody may be asked.
    CHECK(!MayLoad("http://127.0.0.1:0/", 0) && !MayLoad("http://127.0.0.1:17337/", 0));

    for (const char* good : {"https://www.capframex.com/", "https://github.com/CXWorld/CapFrameX/releases?x=1&y=%20#z", "https://a"}) CHECK_FOR(good, IsExternalLink(good));
    for (const char* bad : {"http://www.capframex.com/", "https://", "https:///x", "https://user@evil/", "https://capframex.com@evil/x", "file:///C:/Windows/System32/calc.exe", "ms-settings:", "javascript:1",
                            "https://a/\"x", "https://a/'x", "https://a/ b", "https://a\\b", "https://a/`x`", "HTTPS://a", "https://a/\n", "C:\\x.exe", ""})
        CHECK_FOR(bad, !IsExternalLink(bad));
    CHECK(!IsExternalLink("https://a/" + std::string(3000, 'x')));
    // A name behind the host is no name in it.
    CHECK(IsExternalLink("https://a/@b"));

    const auto root = std::filesystem::temp_directory_path() / "cx-rules-test";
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
    return failures ? 1 : 0;
}
