#pragma once

#include "bridge.h"
#include "host.h"
#include "include/cef_app.h"

namespace cx::host {

// CEF's view of the program, in the main process and in each of the others.
class App final : public CefApp, public CefBrowserProcessHandler, public CefRenderProcessHandler {
public:
    // In the main process with what the window needs; elsewhere without.
    explicit App(CefRefPtr<Host> host = nullptr, std::filesystem::path page = {}, std::shared_ptr<PageConfig> config = {})
        : host_(std::move(host)), page_(std::move(page)), config_(std::move(config)) {}

    CefRefPtr<CefBrowserProcessHandler> GetBrowserProcessHandler() override { return this; }
    CefRefPtr<CefRenderProcessHandler> GetRenderProcessHandler() override { return this; }
    void OnRegisterCustomSchemes(CefRawPtr<CefSchemeRegistrar> registrar) override { RegisterScheme(registrar); }
    void OnBeforeCommandLineProcessing(const CefString& type, CefRefPtr<CefCommandLine> line) override;

    void OnContextInitialized() override;
    bool OnAlreadyRunningAppRelaunch(CefRefPtr<CefCommandLine>, const CefString&) override;
    void OnContextCreated(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, CefRefPtr<CefV8Context> context) override;
    void OnContextReleased(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefV8Context> context) override { bridge::Forget(context); }
    bool OnProcessMessageReceived(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefProcessId source, CefRefPtr<CefProcessMessage> message) override;

private:
    CefRefPtr<Host> host_;
    std::filesystem::path page_;
    std::shared_ptr<PageConfig> config_;
    IMPLEMENT_REFCOUNTING(App);
};

}  // namespace cx::host
