// Port and token out of the runtime folder: what is taken for one, and what is not.
#include <chrono>
#include <filesystem>
#include <fstream>
#include <type_traits>
#include <ostream>

#include "check.h"
#include "folder.h"
#include "endpoint.h"
#include "source.h"

using namespace cx::service;

namespace {

const std::string kToken = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdE";

template <typename T>
concept Printable = requires(std::ostream& stream, const T& value) { stream << value; };

void Write(const std::filesystem::path& path, const std::string& text) { std::ofstream(path, std::ios::binary) << text; }

}  // namespace

int main() {
    for (const char* good : {"17337", "17337\r\n", " 1 ", "65535"}) CHECK_FOR(good, ParsePort(good));
    for (const char* bad : {"", " ", "0", "65536", "-1", "+5", "1e3", "17337 x", "0x50", "17337;"}) CHECK_FOR(bad, !ParsePort(bad));

    CHECK(Token::Parse(kToken + "\n") && Token::Parse(kToken)->Reveal() == kToken);
    for (const std::string& bad : {std::string(), std::string("short"), kToken + "\"", kToken + "</script>", kToken + " x", kToken + "\r\nEvil: 1", std::string(300, 'a')})
        CHECK_FOR(bad.c_str(), !Token::Parse(bad));
    // Nobody writes one into a log by accident.
    static_assert(!Printable<Token> && !std::is_convertible_v<Token, std::string>);

    const auto folder = OwnPlace("cx-endpoint-test");
    std::filesystem::remove_all(folder);
    std::filesystem::create_directory(folder);
    RuntimeFolder files(folder);
    CHECK(!files.Read());
    Write(folder / "service.port", "17400");
    CHECK(!files.Read());
    Write(folder / "service.token", kToken);
    const auto endpoint = files.Read();
    CHECK(endpoint && endpoint->port == 17400 && endpoint->token.Reveal() == kToken);
    // Read anew every time: a service that was started again has another one.
    Write(folder / "service.port", "17401");
    CHECK(files.Read() && files.Read()->port == 17401);
    Write(folder / "service.port", std::string(100000, '1'));
    CHECK(!files.Read());

    // "Exit" is news only about the service that is there. One the service before it left, and this one could not remove, would close every window.
    using namespace std::chrono_literals;
    const auto began = std::filesystem::last_write_time(folder / "service.port");
    CHECK(!files.WasExited());
    Write(folder / "service.exit", "");
    std::filesystem::last_write_time(folder / "service.exit", began - 1s);
    CHECK(!files.WasExited());
    std::filesystem::last_write_time(folder / "service.exit", began);
    CHECK(files.WasExited());
    std::filesystem::last_write_time(folder / "service.exit", began + 1s);
    CHECK(files.WasExited());
    // The port goes when the service has ended.
    std::filesystem::last_write_time(folder / "service.exit", began - 1s);
    std::filesystem::remove(folder / "service.port");
    CHECK(files.WasExited());
    std::filesystem::remove(folder / "service.exit");
    CHECK(!files.WasExited());
    std::filesystem::remove_all(folder);

    CHECK(Source("Platform/ServiceEndpointFile.cs").find("FileName = \"service.port\"") != std::string::npos);
    CHECK(Source("Platform/ServiceExitFile.cs").find("FileName = \"service.exit\"") != std::string::npos);
    CHECK(Source("Security/SessionTokenStore.cs").find("FileName = \"service.token\"") != std::string::npos);
    return failures ? 1 : 0;
}
