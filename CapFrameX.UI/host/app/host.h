#pragma once

#include <atomic>
#include <filesystem>
#include <functional>
#include <memory>
#include <string>
#include <thread>

#include "include/cef_client.h"
#include "include/views/cef_window.h"
#include "page_scheme.h"
#include "rules.h"
#include "service_link.h"

namespace cx::host {

// Looks for the service, or starts it, and says how that went. Runs on a thread of its own.
using FindService = std::function<service::Connection(const std::function<void(service::Progress)>&)>;

struct Settings {
    Mode mode = Mode::Full;
    FindService find;
    std::shared_ptr<PageConfig> config;
    // Opens an address of the web in the system's browser. Only given what IsExternalLink lets through.
    std::function<void(const std::string&)> open;
    // Gives a new window its icon.
    std::function<void(CefWindowHandle)> dress;
    // Says something for the log. Never given a token.
    std::function<void(const std::string&)> say;
};

// The one window: the page in a CefWindow without a frame, and everything that page is not allowed to do. On CEF's UI thread unless said.
class Host final : public CefClient,
                   public CefLifeSpanHandler,
                   public CefRequestHandler,
                   public CefResourceRequestHandler,
                   public CefPermissionHandler,
                   public CefDragHandler,
                   public CefContextMenuHandler,
                   public CefDownloadHandler,
                   public CefDisplayHandler {
public:
    explicit Host(Settings settings) : settings_(std::move(settings)) {}
    ~Host() override;

    void OpenWindow();
    // Whether a page was shown, and so the thread of the window runs. From any thread.
    bool HasShown() const { return hasShown_; }
    // Somebody started the program again.
    void ComeForward();

    CefRefPtr<CefLifeSpanHandler> GetLifeSpanHandler() override { return this; }
    CefRefPtr<CefRequestHandler> GetRequestHandler() override { return this; }
    CefRefPtr<CefPermissionHandler> GetPermissionHandler() override { return this; }
    CefRefPtr<CefDragHandler> GetDragHandler() override { return this; }
    CefRefPtr<CefContextMenuHandler> GetContextMenuHandler() override { return this; }
    CefRefPtr<CefDownloadHandler> GetDownloadHandler() override { return this; }
    CefRefPtr<CefDisplayHandler> GetDisplayHandler() override { return this; }

    bool OnProcessMessageReceived(CefRefPtr<CefBrowser> browser, CefRefPtr<CefFrame> frame, CefProcessId source, CefRefPtr<CefProcessMessage> message) override;

    // One window, one browser.
    bool OnBeforePopup(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, int, const CefString& address, const CefString&, cef_window_open_disposition_t, bool byUser, const CefPopupFeatures&, CefWindowInfo&,
                       CefRefPtr<CefClient>&, CefBrowserSettings&, CefRefPtr<CefDictionaryValue>&, bool*) override;
    void OnAfterCreated(CefRefPtr<CefBrowser> browser) override;
    void OnBeforeClose(CefRefPtr<CefBrowser> browser) override;

    // Where it goes and what it loads.
    bool OnBeforeBrowse(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefRequest> request, bool byUser, bool) override;
    bool OnOpenURLFromTab(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, const CefString& address, cef_window_open_disposition_t, bool byUser) override;
    CefRefPtr<CefResourceRequestHandler> GetResourceRequestHandler(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefRequest>, bool, bool, const CefString&, bool&) override { return this; }
    ReturnValue OnBeforeResourceLoad(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefRequest> request, CefRefPtr<CefCallback>) override;
    void OnRenderProcessTerminated(CefRefPtr<CefBrowser> browser, TerminationStatus status, int code, const CefString&) override;

    // What it may ask for.
    bool OnShowPermissionPrompt(CefRefPtr<CefBrowser>, uint64_t, const CefString&, uint32_t wanted, CefRefPtr<CefPermissionPromptCallback> callback) override;
    bool OnRequestMediaAccessPermission(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, const CefString&, uint32_t, CefRefPtr<CefMediaAccessCallback> callback) override;

    void OnDraggableRegionsChanged(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, const std::vector<CefDraggableRegion>& regions) override;
    void OnBeforeContextMenu(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefContextMenuParams> parameters, CefRefPtr<CefMenuModel> menu) override;
    bool CanDownload(CefRefPtr<CefBrowser>, const CefString& address, const CefString&) override;
    bool OnBeforeDownload(CefRefPtr<CefBrowser>, CefRefPtr<CefDownloadItem>, const CefString& name, CefRefPtr<CefBeforeDownloadCallback> callback) override;
    void OnAddressChange(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, const CefString& address) override;
    bool OnConsoleMessage(CefRefPtr<CefBrowser>, cef_log_severity_t level, const CefString& message, const CefString& source, int line) override;

private:
    class Window;

    void Look();
    void Show(const char* state, const service::Connection* connection);
    void SetLayout(Mode mode, Size wanted);
    void Follow(const CefString& address, bool byUser);

    Settings settings_;
    CefRefPtr<CefWindow> window_;
    CefRefPtr<CefBrowser> browser_;
    std::thread search_;
    bool searching_ = false;
    std::atomic<bool> hasShown_ = false;
    // What the start page has to show once it is there.
    std::string shown_;
    int crashes_ = 0;

    IMPLEMENT_REFCOUNTING(Host);
};

}  // namespace cx::host
