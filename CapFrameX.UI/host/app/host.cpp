#include "host.h"

#include <algorithm>
#include <tuple>

#include "bridge.h"
#include "include/base/cef_callback.h"
#include "include/cef_app.h"
#include "include/cef_parser.h"
#include "include/views/cef_browser_view.h"
#include "include/views/cef_display.h"
#include "include/wrapper/cef_closure_task.h"
#include "include/wrapper/cef_helpers.h"

namespace cx::host {
namespace {

class View final : public CefBrowserViewDelegate {
public:
    // No address bar, no tabs, nothing of Chrome's around the page.
    cef_runtime_style_t GetBrowserRuntimeStyle() override { return CEF_RUNTIME_STYLE_ALLOY; }

private:
    IMPLEMENT_REFCOUNTING(View);
};

}  // namespace

class Host::Window final : public CefWindowDelegate {
public:
    Window(CefRefPtr<Host> host, CefRefPtr<CefBrowserView> view) : host_(std::move(host)), view_(std::move(view)) {}

    void OnWindowCreated(CefRefPtr<CefWindow> window) override {
        host_->window_ = window;
        window->AddChildView(view_);
        window->SetTitle("CapFrameX");
        if (host_->settings_.dress) host_->settings_.dress(window->GetWindowHandle());
        window->Show();
        view_->RequestFocus();
    }
    void OnWindowDestroyed(CefRefPtr<CefWindow> window) override {
        view_ = nullptr;
        // Not where the next one is there already.
        if (!host_->window_ || !host_->window_->IsSame(window)) return;
        host_->window_ = nullptr;
        host_->gone_ = true;
    }
    CefRect GetInitialBounds(CefRefPtr<CefWindow>) override {
        const auto area = CefDisplay::GetPrimaryDisplay()->GetWorkArea();
        const auto size = Limit(DefaultSize(host_->settings_.mode), host_->settings_.mode, {area.width, area.height});
        return {area.x + (area.width - size.width) / 2, area.y + (area.height - size.height) / 2, size.width, size.height};
    }
    CefSize GetMinimumSize(CefRefPtr<CefView>) override {
        const auto size = SmallestSize(host_->settings_.mode);
        return {size.width, size.height};
    }
    // The page draws the title bar.
    bool IsFrameless(CefRefPtr<CefWindow>) override { return true; }
    bool CanClose(CefRefPtr<CefWindow>) override {
        // The page has nothing to say against it, so this is the end of the window.
        host_->closing_ = true;
        const auto browser = view_ ? view_->GetBrowser() : nullptr;
        return !browser || browser->GetHost()->TryCloseBrowser();
    }
    cef_runtime_style_t GetWindowRuntimeStyle() override { return CEF_RUNTIME_STYLE_ALLOY; }

private:
    CefRefPtr<Host> host_;
    CefRefPtr<CefBrowserView> view_;
    IMPLEMENT_REFCOUNTING(Window);
};

void Host::End() {
    clock_.Stop();
    if (search_.joinable()) search_.join();
    if (watch_.joinable()) watch_.join();
}

void Host::Begin() {
    OpenWindow();
    Look();
    watch_ = std::thread([this] { Watch(); });
}

void Host::OpenWindow() {
    CEF_REQUIRE_UI_THREAD();
    CefBrowserSettings settings;
    // What the system's own window background is until the page has drawn.
    settings.background_color = 0;
    const auto view = CefBrowserView::CreateBrowserView(this, kStart, settings, nullptr, nullptr, new View());
    CefWindow::CreateTopLevelWindow(new Window(this, view));
}

void Host::ComeForward() {
    settings_.say(closing_ ? "started again while it closes" : "started a second time");
    if (settings_.heard) settings_.heard();
    // Then there is another window as soon as this one is gone (OnBeforeClose).
    again_ = closing_;
    if (!window_) return;
    if (window_->IsMinimized()) window_->Restore();
    window_->Activate();
    window_->BringToTop();
}

void Host::Look() {
    CEF_REQUIRE_UI_THREAD();
    if (searching_) return;
    searching_ = true;
    if (search_.joinable()) search_.join();
    // The window is there at once; this may take half a minute.
    search_ = std::thread([this] {
        const CefRefPtr<Host> host(this);
        const auto connection = settings_.find(clock_, [host](service::Progress progress) {
            CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, bool slow) { self->Show(slow ? "slow" : "starting", nullptr); }, host, progress == service::Progress::StillStarting));
        });
        CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, service::Connection result) {
            self->searching_ = false;
            if (result.endpoint) {
                self->settings_.say(result.started ? "service: started" : "service: attached");
                self->Use(*result.endpoint);
            } else {
                self->Show("failed", &result);
            }
        }, host, connection));
    });
}

// The service may end and be started again, by an update or from its icon, and has another token then, which the page cannot learn by itself.
void Host::Watch() {
    for (;;) {
        clock_.Sleep(std::chrono::seconds(2));
        if (clock_.Stopped()) return;
        if (searching_) continue;
        if (const auto another = settings_.another(settings_.config->Endpoint())) {
            CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, service::Endpoint endpoint) {
                if (self->searching_) return;
                self->settings_.say("service: another one answers");
                self->Use(endpoint);
            }, CefRefPtr<Host>(this), *another));
        }
    }
}

void Host::Use(const service::Endpoint& endpoint) {
    settings_.config->Set(endpoint);
    if (!browser_) return;
    // The view the user is in is its address. What was not saved in it is in the service, or was lost with that.
    const auto frame = browser_->GetMainFrame();
    const std::string now = frame->GetURL();
    frame->LoadURL(IsOwnPage(now) && now != kStart ? now : kHome);
}

void Host::Show(const char* state, const service::Connection* connection) {
    shown_ = std::string("window.cxStart?.('") + state + "'";
    if (connection && connection->failure) {
        const auto& failure = *connection->failure;
        const std::string problem(service::NameOf(failure.problem)), repair(service::NameOf(service::RepairFor(failure.problem)));
        settings_.say("service: " + problem + " (" + std::to_string(failure.code) + ")");
        shown_ += ",'" + problem + "','" + repair + "'," + std::to_string(failure.code);
    }
    shown_ += ")";
    // Fixed words and a number: nothing of it comes from outside.
    if (browser_ && std::string(browser_->GetMainFrame()->GetURL()) == kStart) browser_->GetMainFrame()->ExecuteJavaScript(shown_, kStart, 0);
}

bool Host::OnProcessMessageReceived(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, CefProcessId source, CefRefPtr<CefProcessMessage> message) {
    CEF_REQUIRE_UI_THREAD();
    // A renderer is what an attacker has first: nothing it says is believed but the name of a call.
    if (source != PID_RENDERER || !frame->IsMain() || !IsOwnPage(std::string(frame->GetURL())) || !window_) return true;
    const std::string name = message->GetName();
    if (name == bridge::kMinimize) window_->Minimize();
    else if (name == bridge::kToggleMaximize) window_->IsMaximized() ? window_->Restore() : window_->Maximize();
    else if (name == bridge::kClose) window_->Close();
    else if (name == bridge::kReady && !shown_.empty()) frame->ExecuteJavaScript(shown_, kStart, 0);
    else if (name == bridge::kRetry) Look();
    else if (name == bridge::kSetLayout) {
        const auto list = message->GetArgumentList();
        if (const auto mode = ParseMode(std::string(list->GetString(0)))) SetLayout(*mode, {list->GetInt(1), list->GetInt(2)});
    }
    return true;
}

void Host::SetLayout(Mode mode, Size wanted) {
    if (mode == settings_.mode || window_->IsMaximized()) {
        settings_.mode = mode;
        return;
    }
    settings_.mode = mode;
    const auto display = window_->GetDisplay();
    const auto area = display ? display->GetWorkArea() : CefDisplay::GetPrimaryDisplay()->GetWorkArea();
    const auto size = Limit(wanted, mode, {area.width, area.height});
    const auto now = window_->GetBounds();
    // Around where it is, and on the screen as a whole.
    const int x = std::clamp(now.x + (now.width - size.width) / 2, area.x, std::max(area.x, area.x + area.width - size.width));
    const int y = std::clamp(now.y, area.y, std::max(area.y, area.y + area.height - size.height));
    window_->SetBounds({x, y, size.width, size.height});
}

bool Host::OnBeforePopup(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, int, const CefString& address, const CefString&, cef_window_open_disposition_t, bool byUser, const CefPopupFeatures&, CefWindowInfo&,
                         CefRefPtr<CefClient>&, CefBrowserSettings&, CefRefPtr<CefDictionaryValue>&, bool*) {
    Follow(address, byUser);
    return true;
}

void Host::OnAfterCreated(CefRefPtr<CefBrowser> browser) {
    browser_ = browser;
    // The service may have answered before the browser was there.
    if (settings_.config->Port() != 0) browser->GetMainFrame()->LoadURL(kHome);
}

void Host::OnBeforeClose(CefRefPtr<CefBrowser>) {
    browser_ = nullptr;
    settings_.say("window: closed");
    if (!again_) return CefQuitMessageLoop();
    again_ = closing_ = false;
    gone_ = false;
    CefPostTask(TID_UI, base::BindOnce(&Host::OpenWindow, CefRefPtr<Host>(this)));
}

bool Host::OnBeforeBrowse(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefRequest> request, bool byUser, bool) {
    if (IsOwnPage(std::string(request->GetURL()))) return false;
    Follow(request->GetURL(), byUser);
    return true;
}

bool Host::OnOpenURLFromTab(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, const CefString& address, cef_window_open_disposition_t, bool byUser) {
    Follow(address, byUser);
    return true;
}

void Host::Follow(const CefString& address, bool byUser) {
    const std::string text = address;
    if (const auto link = ExternalLink(text); link && byUser) settings_.open(std::string(*link));
    else settings_.say("refused to go to another page");
}

CefResourceRequestHandler::ReturnValue Host::OnBeforeResourceLoad(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefRequest> request, CefRefPtr<CefCallback>) {
    if (MayLoad(std::string(request->GetURL()), settings_.config->Port())) return RV_CONTINUE;
    settings_.say("refused to load something from elsewhere");
    return RV_CANCEL;
}

void Host::OnRenderProcessTerminated(CefRefPtr<CefBrowser> browser, TerminationStatus status, int code, const CefString&) {
    settings_.say("the page's process ended: status " + std::to_string(status) + ", code " + std::to_string(code));
    // Once more, and again; a page that crashes every time is not loaded for ever.
    if (++crashes_ <= 3) browser->GetMainFrame()->LoadURL(settings_.config->Port() != 0 ? kHome : kStart);
}

bool Host::OnShowPermissionPrompt(CefRefPtr<CefBrowser>, uint64_t, const CefString&, uint32_t wanted, CefRefPtr<CefPermissionPromptCallback> callback) {
    // What the page needs is allowed before it is loaded (App::OnContextInitialized).
    settings_.say("refused the permission " + std::to_string(wanted));
    callback->Continue(CEF_PERMISSION_RESULT_DENY);
    return true;
}

bool Host::OnRequestMediaAccessPermission(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, const CefString&, uint32_t, CefRefPtr<CefMediaAccessCallback> callback) {
    callback->Cancel();
    return true;
}

void Host::OnDraggableRegionsChanged(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, const std::vector<CefDraggableRegion>& regions) {
    if (window_ && frame->IsMain()) window_->SetDraggableRegions(regions);
}

void Host::OnBeforeContextMenu(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame>, CefRefPtr<CefContextMenuParams> parameters, CefRefPtr<CefMenuModel> menu) {
    // Cut, copy and paste in a text field; Chromium's own menu for a page has nothing for a program.
    menu->Clear();
    if (!parameters->IsEditable()) {
        if (!parameters->GetSelectionText().empty()) menu->AddItem(MENU_ID_COPY, "Copy");
        return;
    }
    const auto state = parameters->GetEditStateFlags();
    for (const auto& [command, text, flag] : {std::tuple{MENU_ID_CUT, "Cut", CM_EDITFLAG_CAN_CUT}, std::tuple{MENU_ID_COPY, "Copy", CM_EDITFLAG_CAN_COPY},
                                              std::tuple{MENU_ID_PASTE, "Paste", CM_EDITFLAG_CAN_PASTE}, std::tuple{MENU_ID_SELECT_ALL, "Select all", CM_EDITFLAG_CAN_SELECT_ALL}}) {
        menu->AddItem(command, text);
        menu->SetEnabled(command, (state & flag) != 0);
    }
}

bool Host::CanDownload(CefRefPtr<CefBrowser>, const CefString& address, const CefString&) {
    // A file the page made. Nothing is fetched from anywhere to be saved.
    return std::string(address).starts_with("blob:app://capframex/");
}

bool Host::OnBeforeDownload(CefRefPtr<CefBrowser>, CefRefPtr<CefDownloadItem>, const CefString& name, CefRefPtr<CefBeforeDownloadCallback> callback) {
    // Where it goes says the user, in the dialog of the system.
    callback->Continue(name, true);
    return true;
}

void Host::OnAddressChange(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, const CefString& address) {
    if (!frame->IsMain()) return;
    hasShown_ = true;
    // An empty page is the one that OnBeforeBrowse is not asked about.
    if (!IsOwnPage(std::string(address))) frame->LoadURL(settings_.config->Port() != 0 ? kHome : kStart);
}

bool Host::OnConsoleMessage(CefRefPtr<CefBrowser>, cef_log_severity_t level, const CefString& message, const CefString&, int line) {
#ifdef CX_HOST_MEASURE
    // May have an address with a token in it: only a build for measuring says it.
    if (level >= LOGSEVERITY_WARNING) settings_.say("console, line " + std::to_string(line) + ": " + std::string(message).substr(0, 400));
#else
    static_cast<void>(level), static_cast<void>(message), static_cast<void>(line);
#endif
    return true;
}

}  // namespace cx::host
