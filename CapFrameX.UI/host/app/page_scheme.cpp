#include "page_scheme.h"

#include <fstream>
#include <iterator>

#include "include/cef_parser.h"
#include "include/wrapper/cef_helpers.h"
#include "rules.h"
#include "start_page.h"

namespace cx::host {
namespace {

// An answer that is there as a whole. The largest file of the page has half a megabyte.
class Answer final : public CefResourceHandler {
public:
    Answer(int status, std::string_view type, std::string body, std::uint16_t port) : status_(status), type_(type), body_(std::move(body)), port_(port) {}

    bool Open(CefRefPtr<CefRequest>, bool& handled, CefRefPtr<CefCallback>) override {
        handled = true;
        return true;
    }
    void GetResponseHeaders(CefRefPtr<CefResponse> response, int64_t& length, CefString&) override {
        response->SetStatus(status_);
        response->SetMimeType(type_);
        if (type_.starts_with("text/")) response->SetCharset("utf-8");
        CefResponse::HeaderMap headers;
        headers.emplace("Content-Security-Policy", ContentSecurityPolicy(port_));
        headers.emplace("X-Content-Type-Options", "nosniff");
        headers.emplace("Referrer-Policy", "no-referrer");
        // The files change with an update only, but where the service answers does with every start of it.
        headers.emplace("Cache-Control", "no-store");
        response->SetHeaderMap(headers);
        length = static_cast<int64_t>(body_.size());
    }
    bool Read(void* out, int wanted, int& read, CefRefPtr<CefResourceReadCallback>) override {
        const auto left = body_.size() - at_;
        read = static_cast<int>(std::min(left, static_cast<std::size_t>(wanted)));
        memcpy(out, body_.data() + at_, static_cast<std::size_t>(read));
        at_ += static_cast<std::size_t>(read);
        return read > 0;
    }
    void Cancel() override {}

private:
    int status_;
    std::string type_;
    std::string body_;
    std::uint16_t port_;
    std::size_t at_ = 0;
    IMPLEMENT_REFCOUNTING(Answer);
};

std::optional<std::string> ReadFile(const std::filesystem::path& path) {
    std::ifstream file(path, std::ios::binary);
    if (!file) return std::nullopt;
    return std::string(std::istreambuf_iterator<char>(file), {});
}

}  // namespace

CefRefPtr<CefResourceHandler> PageScheme::Create(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, const CefString&, CefRefPtr<CefRequest> request) {
    const auto endpoint = config_->Endpoint();
    const std::uint16_t port = endpoint ? endpoint->port : std::uint16_t{0};
    const auto nothing = [&] { return new Answer(404, "text/plain", "", port); };

    CefURLParts parts;
    const std::string method = request->GetMethod();
    if ((method != "GET" && method != "HEAD") || !CefParseURL(request->GetURL(), parts) || CefString(&parts.host) != kDomain) return nothing();
    const std::string path = CefString(&parts.path);

    if (path == "/host/start.html") return new Answer(200, "text/html", std::string(kStartHtml), port);
    if (path == "/host/start.js") return new Answer(200, "text/javascript", std::string(kStartJs), port);
    if (path == "/host/start.css") return new Answer(200, "text/css", std::string(kStartCss), port);
    if (path == "/host/config.js") return endpoint ? new Answer(200, "text/javascript", ConfigScript(port, endpoint->token.Reveal(), config_->mode), port) : nothing();

    if (path == "/host/opened") {
        const auto opened = method == "GET" ? config_->TakeOpened() : std::nullopt;
        std::error_code error;
        const bool readable = opened && std::filesystem::is_regular_file(*opened, error) && std::filesystem::file_size(*opened, error) <= kLargestOpened && !error;
        auto content = readable ? ReadFile(*opened) : std::nullopt;
        return content ? new Answer(200, "application/octet-stream", std::move(*content), port) : nothing();
    }

    const auto file = FindPageFile(root_, path);
    auto body = file ? ReadFile(file->path) : std::nullopt;
    if (!body) return nothing();
    return new Answer(200, file->type, file->type == "text/html" ? WithConfig(*body) : std::move(*body), port);
}

void RegisterScheme(CefRawPtr<CefSchemeRegistrar> registrar) {
    registrar->AddCustomScheme(kScheme, CEF_SCHEME_OPTION_STANDARD | CEF_SCHEME_OPTION_SECURE | CEF_SCHEME_OPTION_CORS_ENABLED | CEF_SCHEME_OPTION_FETCH_ENABLED);
}

}  // namespace cx::host
