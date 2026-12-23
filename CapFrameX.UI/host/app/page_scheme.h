#pragma once

#include <filesystem>
#include <memory>
#include <mutex>
#include <optional>
#include <string>

#include "endpoint.h"
#include "include/cef_scheme.h"

namespace cx::host {

// What the page is told of the service. Set from the thread that looks for it, read from CEF's.
class PageConfig {
public:
    void Set(std::optional<service::Endpoint> endpoint) { const std::scoped_lock lock(gate_); endpoint_ = std::move(endpoint); }
    std::optional<service::Endpoint> Endpoint() const { const std::scoped_lock lock(gate_); return endpoint_; }
    std::uint16_t Port() const { const auto endpoint = Endpoint(); return endpoint ? endpoint->port : std::uint16_t{0}; }

    std::string mode;

private:
    mutable std::mutex gate_;
    std::optional<service::Endpoint> endpoint_;
};

// Answers app://capframex/ from the folder of the page's production build, and app://capframex/host/ with what the host brings itself:
// the page for the time before there is a service, and the script that tells the application where that is.
//
// The token goes to the page as that script and not by the renderer's own code: a renderer is replaced when it crashes and may be for a
// new page, while this is asked anew with every load, also after the service was started again.
class PageScheme final : public CefSchemeHandlerFactory {
public:
    PageScheme(std::filesystem::path root, std::shared_ptr<PageConfig> config) : root_(std::move(root)), config_(std::move(config)) {}
    CefRefPtr<CefResourceHandler> Create(CefRefPtr<CefBrowser> browser, CefRefPtr<CefFrame> frame, const CefString& scheme, CefRefPtr<CefRequest> request) override;

private:
    std::filesystem::path root_;
    std::shared_ptr<PageConfig> config_;
    IMPLEMENT_REFCOUNTING(PageScheme);
};

// The same in every process.
void RegisterScheme(CefRawPtr<CefSchemeRegistrar> registrar);

}  // namespace cx::host
