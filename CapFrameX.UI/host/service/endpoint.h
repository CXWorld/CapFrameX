#pragma once

#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>
#include <string_view>

namespace cx::service {

// The service's session token. It goes to the page's main frame and into the header of a request, and nowhere else: it has no
// way into a stream, and whoever needs the text has to say so.
class Token {
public:
    // Nothing for a text that is no token. It ends up in a script of the page and in a header, so only the characters the service
    // makes one of come through.
    static std::optional<Token> Parse(std::string_view text);

    const std::string& Reveal() const { return text_; }

private:
    explicit Token(std::string text) : text_(std::move(text)) {}
    std::string text_;
};

// Where the service answers, and what lets a program of this user in.
struct Endpoint {
    std::uint16_t port;
    Token token;
};

// A port as the service writes it: a number from 1 to 65535 and nothing else.
std::optional<std::uint16_t> ParsePort(std::string_view text);

// What the running service has written into its runtime folder (ServiceEndpointFile, SessionTokenStore). Nothing where one of the
// two is missing or no such text. A service that was killed leaves both behind: only an answer says that it lives.
class ServiceFiles {
public:
    virtual ~ServiceFiles() = default;
    virtual std::optional<Endpoint> Read() = 0;
};

class RuntimeFolder final : public ServiceFiles {
public:
    explicit RuntimeFolder(std::filesystem::path folder) : folder_(std::move(folder)) {}
    std::optional<Endpoint> Read() override;
    // Whether the user has ended the service, by "Exit": it leaves a file then (ServiceExitFile), and not after an error or a logoff.
    // Only one that is not older than the service that is there.
    bool WasExited() const;

private:
    std::filesystem::path folder_;
};

}  // namespace cx::service
