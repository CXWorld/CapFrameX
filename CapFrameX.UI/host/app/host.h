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
#include "placement.h"
#include "rules.h"
#include "service_link.h"

namespace cx::host {

// Both run on threads of their own.
// Looks for the service, or starts it, and says how that went. Gives up when the clock is stopped.
using FindService = std::function<service::Connection(service::Clock&, const service::Tell&)>;
// The service that answers now, if it is another than the known one.
using FindAnother = std::function<std::optional<service::Endpoint>(const std::optional<service::Endpoint>&)>;

// What came of something the user asked for.
enum class Outcome { Done, Cancelled, Refused, Failed };

// What became of bringing the window to the front.
enum class Front { Yes, OverTheOthers, No };

struct Settings {
    // The mode the start named, if it did.
    std::optional<Mode> mode;
    // Where the places of the windows are kept.
    std::filesystem::path placements;
    FindService find;
    FindAnother another;
    // Whether the user has ended the service, by "Exit" of its icon. On a thread of its own as well.
    std::function<bool()> exited;
    std::shared_ptr<PageConfig> config;
    // Opens an address of the web in the system's browser. Only given what is on the list of ExternalLink.
    std::function<void(const std::string&)> open;
    // Answers the second start that it was heard.
    std::function<void()> heard;
    // These run on a thread of their own and may take their time.
    // Asks the service, by a path of its API: what it answers, if it does.
    std::function<std::optional<std::string>(const std::string&)> ask;
    // Shows a file in its folder, or a folder, in the system's file manager.
    std::function<bool(const std::filesystem::path&, bool folder)> show;
    // Has the user say where a file goes, by its name and ending; or choose a folder, beginning at the given one. And ends either from another thread.
    std::function<std::optional<std::filesystem::path>(CefWindowHandle, const std::filesystem::path& name, std::string_view ending)> saveAs;
    std::function<std::optional<std::filesystem::path>(CefWindowHandle, Purpose, const std::filesystem::path&)> choose;
    std::function<void()> endChoosing;
    // The last lines of the service's log.
    std::function<std::optional<std::string>()> endOfLog;
    // Does what helps against a failure of the service.
    std::function<Outcome(service::Repair, CefWindowHandle)> repair;
    // Brings the window to the front, and has it take the keyboard, or what is over it. Where the system keeps the keyboard elsewhere, it lies over the
    // others all the same when it is asked for once more; not at its first start, when the user may have gone on with something else.
    std::function<Front(CefWindowHandle, bool onceMore)> raise;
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
    explicit Host(Settings settings);

    // The window, and the search for the service.
    void Begin();
    // Whether there is no page yet and nobody has closed the window either. From any thread.
    bool StillOpening() const { return !hasShown_ && !gone_; }
    // Somebody started the program again, with a file or without one.
    void ComeForward(std::optional<std::filesystem::path> file);
    // After the last message and before CEF is shut down: ends the threads. False where one of them does not come to its end: then nothing of this may be taken
    // down, and the program has to be ended as it is.
    bool End();
    void Say(const std::string& what) { settings_.say(what); }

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
    void OnDownloadUpdated(CefRefPtr<CefBrowser>, CefRefPtr<CefDownloadItem> item, CefRefPtr<CefDownloadItemCallback>) override;
    void OnAddressChange(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, const CefString& address) override;
    bool OnConsoleMessage(CefRefPtr<CefBrowser>, cef_log_severity_t level, const CefString& message, const CefString& source, int line) override;

private:
    class Window;

    void OpenWindow();
    void Look();
    void Watch();
    void Use(const service::Endpoint& endpoint);
    void Show(const char* state, const service::Connection* connection, const char* note = "", std::uint32_t number = 0);

    // The window's place.
    Area Opening();
    void Moved();
    void ToTheFront(bool onceMore);
    void Keep();
    void SetLayout(Mode mode, Size wanted, std::optional<bool> remember);

    // What the page asks for and waits for, one at a time.
    void Question(const std::string& name, CefRefPtr<CefFrame> frame, int number, const std::string& about);
    bool Errand(std::function<void()> work);
    // Tells the page what came of the file it wanted to save, if it asked.
    void Tell(const std::string& what);
    void Again();
    void Repair();
    void Follow(const CefString& address, bool byUser);

    Settings settings_;
    Mode mode_;
    Placements placements_;
    // The window as it is when it is neither maximised nor minimised.
    Area normal_{};
    bool opensMaximised_ = false;
    CefRefPtr<CefWindow> window_;
    CefRefPtr<CefBrowser> browser_;
    service::SteadyClock clock_;
    std::thread search_;
    std::thread watch_;
    std::thread errand_;
    bool busy_ = false;
    std::atomic<bool> working_ = false;
    std::chrono::steady_clock::time_point shownLast_{};
    // The file that is being saved, from the question of the page or from the start of the download, whichever comes first.
    struct Saving {
        CefRefPtr<CefFrame> frame;
        int number = 0;
        std::uint32_t download = 0;
        std::filesystem::path name;
    };
    std::optional<Saving> saving_;
    // Why there is no service, as long as that is what the page says, and the view the user was in before.
    std::optional<service::Failure> failure_;
    bool logShown_ = false;
    std::string view_ = kHome;
    std::atomic<bool> searching_ = false;
    // Whether the application has a service, or had one until just now.
    std::atomic<bool> attached_ = false;
    std::atomic<bool> hasShown_ = false;
    std::atomic<bool> gone_ = false;
    bool closing_ = false;
    bool again_ = false;
    // What the start page has to show once it is there.
    std::string shown_;
    int crashes_ = 0;

    IMPLEMENT_REFCOUNTING(Host);
};

}  // namespace cx::host
