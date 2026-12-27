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

Area AreaOf(const CefRect& rect) { return {rect.x, rect.y, rect.width, rect.height}; }
CefRect RectOf(const Area& area) { return {area.x, area.y, area.width, area.height}; }

// The text at the end of this way through an answer of the service.
std::optional<std::filesystem::path> PathIn(const std::string& json, std::initializer_list<const char*> way) {
    auto value = CefParseJSON(json.data(), json.size(), JSON_PARSER_RFC);
    for (const char* name : way) {
        const auto part = value && value->GetType() == VTYPE_DICTIONARY ? value->GetDictionary() : nullptr;
        // A copy: what is inside is gone with what it is in.
        const auto inside = part ? part->GetValue(name) : nullptr;
        value = inside ? inside->Copy() : nullptr;
    }
    if (!value || value->GetType() != VTYPE_STRING || value->GetString().empty()) return std::nullopt;
    return std::filesystem::path(value->GetString().ToString16());
}

std::optional<std::filesystem::path> PathOf(Folder folder, const std::string& json) {
    switch (folder) {
        case Folder::Captures: return PathIn(json, {"paths", "captureDirectory"});
        case Folder::Configuration: return PathIn(json, {"configurationDirectory"});
        case Folder::Data: return PathIn(json, {"dataDirectory"});
        case Folder::Logs: return PathIn(json, {"logDirectory"});
    }
    return std::nullopt;
}

const char* AskFor(Folder folder) { return folder == Folder::Captures ? "/api/settings" : "/api/app/paths"; }

// Null where there is no text: nothing was chosen.
void Reply(CefRefPtr<CefFrame> frame, int number, const CefString* text) {
    const auto message = CefProcessMessage::Create(bridge::kAnswer);
    message->GetArgumentList()->SetInt(0, number);
    if (text) message->GetArgumentList()->SetString(1, *text);
    else message->GetArgumentList()->SetNull(1);
    if (frame->IsValid()) frame->SendProcessMessage(PID_RENDERER, message);
}
void Reply(CefRefPtr<CefFrame> frame, int number, const char* word) {
    const CefString text(word);
    Reply(frame, number, &text);
}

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
        host_->ToTheFront(false);
        host_->Moved();
    }
    void OnWindowBoundsChanged(CefRefPtr<CefWindow>, const CefRect&) override { host_->Moved(); }
    void OnWindowDestroyed(CefRefPtr<CefWindow> window) override {
        view_ = nullptr;
        // Not where the next one is there already.
        if (!host_->window_ || !host_->window_->IsSame(window)) return;
        host_->window_ = nullptr;
        host_->gone_ = true;
    }
    CefRect GetInitialBounds(CefRefPtr<CefWindow>) override {
        return RectOf(host_->Opening());
    }
    cef_show_state_t GetInitialShowState(CefRefPtr<CefWindow>) override { return host_->opensMaximised_ ? CEF_SHOW_STATE_MAXIMIZED : CEF_SHOW_STATE_NORMAL; }
    CefSize GetMinimumSize(CefRefPtr<CefView>) override {
        const auto size = SmallestSize(host_->mode_);
        return {size.width, size.height};
    }
    // The page draws the title bar.
    bool IsFrameless(CefRefPtr<CefWindow>) override { return true; }
    bool CanClose(CefRefPtr<CefWindow>) override {
        // The page has nothing to say against it, so this is the end of the window.
        if (!host_->closing_) host_->Keep();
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

Host::Host(Settings settings) : settings_(std::move(settings)), placements_(Placements::Load(settings_.placements)) { mode_ = settings_.mode.value_or(placements_.mode); }

bool Host::End() {
    clock_.Stop();
    if (search_.joinable()) search_.join();
    if (watch_.joinable()) watch_.join();
    // A dialog that is still open has nobody left to answer to, and would keep the program. Whatever else Windows may ask, it does not do that for ever.
    const auto until = std::chrono::steady_clock::now() + std::chrono::seconds(10);
    while (working_) {
        if (std::chrono::steady_clock::now() > until) return false;
        settings_.endChoosing();
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
    }
    if (errand_.joinable()) errand_.join();
    return true;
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

void Host::ComeForward(std::optional<std::filesystem::path> file) {
    settings_.say(std::string(closing_ ? "started again while it closes" : "started a second time") + (file ? ", with a file" : ""));
    if (settings_.heard) settings_.heard();
    if (file) {
        settings_.config->Open(std::move(*file));
        // The application asks for it. One that is not there yet does so when it is.
        if (browser_ && !closing_ && IsOwnPage(std::string(browser_->GetMainFrame()->GetURL()))) browser_->GetMainFrame()->ExecuteJavaScript("window.cxOpened?.()", kHome, 0);
    }
    // Then there is another window as soon as this one is gone (OnBeforeClose).
    again_ = closing_;
    if (!window_) return;
    if (window_->IsMinimized()) window_->Restore();
    window_->Activate();
    window_->BringToTop();
    ToTheFront(true);
}

void Host::ToTheFront(bool onceMore) {
    if (!settings_.raise) return;
    const Front front = settings_.raise(window_->GetWindowHandle(), onceMore);
    if (front == Front::OverTheOthers) settings_.say("window: over the others, but the keys stay elsewhere");
    if (front == Front::No) settings_.say("window: not in front, the user has gone on elsewhere");
}

void Host::Look() {
    CEF_REQUIRE_UI_THREAD();
    if (searching_) return;
    searching_ = true;
    if (search_.joinable()) search_.join();
    // The window is there at once; this may take half a minute.
    search_ = std::thread([this] {
        const CefRefPtr<Host> host(this);
        const auto connection = settings_.find(clock_, [host](service::Progress progress, std::uint32_t number) {
            const char* const state = progress == service::Progress::Starting ? "starting" : progress == service::Progress::CopyingDatabase ? "copying" : progress == service::Progress::ChangingDatabase ? "changing" : "slow";
            CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, const char* now, std::uint32_t much) { self->Show(now, nullptr, "", much); }, host, state, number));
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
        clock_.Sleep(std::chrono::seconds(1));
        if (clock_.Stopped()) return;
        if (searching_) continue;
        // "Exit" is meant for all of CapFrameX. A service that is gone for another reason leaves the window, which says so and offers to start it.
        if (attached_ && settings_.exited()) {
            CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self) {
                if (!self->attached_.exchange(false) || !self->window_ || self->closing_) return;
                self->settings_.say("service: ended by the user, and the window with it");
                self->window_->Close();
            }, CefRefPtr<Host>(this)));
            continue;
        }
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
    failure_.reset();
    attached_ = true;
    if (!browser_) return;
    // The view the user is in is its address. What was not saved in it is in the service, or was lost with that.
    const auto frame = browser_->GetMainFrame();
    const std::string now = frame->GetURL();
    frame->LoadURL(IsOwnPage(now) && now != kStart ? now : view_);
    view_ = kHome;
}

// Once more, because the user says so. What happens is told by the page for that, and the application comes back in the view it was in.
void Host::Again() {
    if (searching_) return;
    failure_.reset();
    attached_ = false;
    if (browser_) {
        const auto frame = browser_->GetMainFrame();
        const std::string now = frame->GetURL();
        if (IsOwnPage(now) && now != kStart) {
            view_ = now;
            shown_ = "window.cxStart?.('starting')";
            frame->LoadURL(kStart);
        } else Show("starting", nullptr);
    }
    Look();
}

void Host::Repair() {
    // Only what the page offers at this moment.
    if (!failure_ || searching_ || !window_ || !browser_) return;
    const auto what = service::RepairFor(failure_->problem);
    if (what == service::Repair::Retry) return Again();
    if (what == service::Repair::RepairInstallation) return;
    // First what it says, and with another click the file itself.
    if (what == service::Repair::ShowLog && !logShown_) {
        const auto lines = settings_.endOfLog();
        const auto text = CefValue::Create();
        text->SetString(lines.value_or(std::string()));
        // A text from outside: it goes to the page as a string of JSON, and is only ever shown as text there.
        logShown_ = lines.has_value();
        return browser_->GetMainFrame()->ExecuteJavaScript("window.cxLog?.(" + CefWriteJSON(text, JSON_WRITER_DEFAULT).ToString() + ")", kStart, 0);
    }
    Errand([this, what, window = window_->GetWindowHandle()] {
        const auto outcome = settings_.repair(what, window);
        CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, service::Repair done, Outcome came) {
            self->busy_ = false;
            if (!self->failure_) return;
            if (came == Outcome::Done && done != service::Repair::ShowLog) return self->Again();
            service::Connection still;
            still.failure = self->failure_;
            self->Show("failed", &still, came == Outcome::Done ? "" : came == Outcome::Cancelled ? "cancelled" : came == Outcome::Refused ? "refused" : done == service::Repair::ShowLog ? "noLog" : "failed");
        }, CefRefPtr<Host>(this), what, outcome));
    });
}

bool Host::Errand(std::function<void()> work) {
    CEF_REQUIRE_UI_THREAD();
    if (busy_) return false;
    busy_ = true;
    if (errand_.joinable()) errand_.join();
    working_ = true;
    errand_ = std::thread([this, work = std::move(work)] {
        work();
        working_ = false;
    });
    return true;
}

void Host::Question(const std::string& name, CefRefPtr<CefFrame> frame, int number, const std::string& about) {
    if (name == bridge::kChooseFolder) {
        const auto purpose = ParsePurpose(about);
        // A second dialog, or one for nothing: as if the user had chosen nothing.
        if (!purpose || busy_) return Reply(frame, number, static_cast<const CefString*>(nullptr));
        Errand([this, frame, number, what = *purpose, window = window_->GetWindowHandle()] {
            const auto json = what == Purpose::Captures ? settings_.ask(AskFor(Folder::Captures)) : std::nullopt;
            const auto folder = settings_.choose(window, what, (json ? PathOf(Folder::Captures, *json) : std::nullopt).value_or(std::filesystem::path()));
            CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, CefRefPtr<CefFrame> asked, int of, std::optional<std::filesystem::path> chosen) {
                self->busy_ = false;
                const CefString text(chosen ? chosen->u16string() : std::u16string());
                Reply(asked, of, chosen ? &text : nullptr);
            }, CefRefPtr<Host>(this), frame, number, folder));
        });
        return;
    }

    if (name == bridge::kSaved) {
        // One that has begun goes on to be the one that is answered; one that never came is given up.
        if (saving_ && saving_->frame && saving_->download != 0) return Reply(frame, number, "failed");
        if (saving_ && saving_->frame) Reply(saving_->frame, saving_->number, "failed");
        if (!saving_ || saving_->frame) saving_ = Saving{};
        saving_->frame = frame;
        saving_->number = number;
        return;
    }

    if (name == bridge::kOpened) {
        // Its name and nothing of where it is. The page fetches the rest (PageScheme).
        const auto file = settings_.config->Opened();
        const CefString text(file ? file->filename().u16string() : std::u16string());
        return Reply(frame, number, file ? &text : nullptr);
    }

    const auto folder = name == bridge::kOpenFolder ? ParseFolder(about) : std::nullopt;
    const auto now = std::chrono::steady_clock::now();
    // One window of the file manager at a time, and not one after the other without an end.
    if ((!folder && !(name == bridge::kRevealRecord && IsRecordId(about))) || busy_ || now - shownLast_ < std::chrono::seconds(1)) return Reply(frame, number, "failed");
    shownLast_ = now;
    Errand([this, frame, number, folder, about] {
        const auto json = settings_.ask(folder ? AskFor(*folder) : "/api/records/" + about);
        const auto path = !json ? std::nullopt : folder ? PathOf(*folder, *json) : PathIn(*json, {"source", "filePath"});
        std::error_code error;
        const char* const came = !json ? "failed" : !path || !std::filesystem::exists(*path, error) ? "missing" : settings_.show(*path, folder.has_value()) ? "shown" : "failed";
        CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, CefRefPtr<CefFrame> asked, int of, const char* word) {
            self->busy_ = false;
            Reply(asked, of, word);
        }, CefRefPtr<Host>(this), frame, number, came));
    });
}

void Host::Show(const char* state, const service::Connection* connection, const char* note, std::uint32_t number) {
    shown_ = std::string("window.cxStart?.('") + state + "'";
    if (connection && connection->failure) {
        const auto failure = *connection->failure;
        if (!failure_) logShown_ = false;
        failure_ = failure;
        const std::string problem(service::NameOf(failure.problem)), repair(service::NameOf(service::RepairFor(failure.problem)));
        settings_.say("service: " + problem + " (" + std::to_string(failure.code) + ")");
        shown_ += ",'" + problem + "','" + repair + "'," + std::to_string(failure.code) + ",'" + note + "'," + std::to_string(failure.needs);
    } else if (number != 0) {
        shown_ += ",'','',0,''," + std::to_string(number);
    }
    shown_ += ")";
    // Fixed words and numbers: nothing of it comes from outside.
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
    else if (name == bridge::kRetry) Again();
    else if (name == bridge::kRepair) Repair();
    else if (name == bridge::kChooseFolder || name == bridge::kOpenFolder || name == bridge::kRevealRecord || name == bridge::kSaved || name == bridge::kOpened) Question(name, frame, message->GetArgumentList()->GetInt(0), message->GetArgumentList()->GetString(1));
    else if (name == bridge::kSetLayout) {
        const auto list = message->GetArgumentList();
        const auto remember = list->GetType(3) == VTYPE_BOOL ? std::optional(list->GetBool(3)) : std::nullopt;
        if (const auto mode = ParseMode(std::string(list->GetString(0)))) SetLayout(*mode, {list->GetInt(1), list->GetInt(2)}, remember);
    }
    return true;
}

Area Host::Opening() {
    std::vector<CefRefPtr<CefDisplay>> displays;
    CefDisplay::GetAllDisplays(displays);
    std::vector<std::int64_t> there;
    for (const auto& display : displays) there.push_back(display->GetID());
    const auto place = placements_.remember ? placements_.Find(mode_, there) : std::nullopt;
    opensMaximised_ = place && place->maximised;
    normal_ = Middle(DefaultSize(mode_), mode_, AreaOf(CefDisplay::GetPrimaryDisplay()->GetWorkArea()));
    for (const auto& display : displays)
        if (place && display->GetID() == place->display) normal_ = Fit(*place, AreaOf(display->GetWorkArea()));
    return normal_;
}

void Host::Moved() {
    if (window_ && !window_->IsMaximized() && !window_->IsMinimized()) normal_ = AreaOf(window_->GetBounds());
}

void Host::Keep() {
    if (!window_) return;
    const auto display = window_->IsMinimized() ? CefDisplay::GetDisplayMatchingBounds(RectOf(normal_), false) : window_->GetDisplay();
    if (!display) return;
    const auto room = display->GetWorkArea();
    placements_.Keep({mode_, display->GetID(), {normal_.x - room.x, normal_.y - room.y, normal_.width, normal_.height}, window_->IsMaximized()});
    if (!placements_.Save(settings_.placements)) settings_.say("the place of the window was not kept");
}

void Host::SetLayout(Mode mode, Size asked, std::optional<bool> remember) {
    const bool changed = remember && *remember != placements_.remember;
    if (changed) placements_.remember = *remember;
    if (mode == mode_) {
        if (changed) placements_.Save(settings_.placements);
        return;
    }
    // The mode that ends keeps its place, and the new one has its own.
    placements_.mode = mode;
    Keep();
    mode_ = mode;
    const auto display = window_->GetDisplay() ? window_->GetDisplay() : CefDisplay::GetPrimaryDisplay();
    const auto room = AreaOf(display->GetWorkArea());
    const auto place = placements_.remember ? placements_.Find(mode, {display->GetID()}) : std::nullopt;
    const auto wanted = Limit(asked, mode, {room.width, room.height});
    const auto was = normal_;
    if (window_->IsMaximized()) window_->Restore();
    if (place) window_->SetBounds(RectOf(Fit(*place, room)));
    // Else around where it is, and on the screen as a whole.
    else window_->SetBounds(RectOf(Fit({mode, 0, {was.x - room.x + (was.width - wanted.width) / 2, was.y - room.y, wanted.width, wanted.height}, false}, room)));
    if (place && place->maximised) window_->Maximize();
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

bool Host::OnBeforeDownload(CefRefPtr<CefBrowser>, CefRefPtr<CefDownloadItem> item, const CefString& name, CefRefPtr<CefBeforeDownloadCallback> callback) {
    // Where it goes says the user. A callback nobody calls is the end of the download.
    if (saving_ && saving_->download != 0) return true;
    if (!saving_) saving_ = Saving{};
    saving_->download = item->GetId();
    const auto ending = SavableAs(std::string(name));
    if (!ending) settings_.say("refused to save a file of another kind");
    if (!ending || !window_ || busy_) {
        Tell("failed");
        return true;
    }
    Errand([this, callback, ending = *ending, named = std::filesystem::path(name.ToString16()), window = window_->GetWindowHandle()] {
        const auto path = settings_.saveAs(window, named, ending);
        CefPostTask(TID_UI, base::BindOnce([](CefRefPtr<Host> self, CefRefPtr<CefBeforeDownloadCallback> goOn, std::optional<std::filesystem::path> to) {
            self->busy_ = false;
            if (!to) return self->Tell("cancelled");
            if (self->saving_) self->saving_->name = to->filename();
            goOn->Continue(to->u16string(), false);
        }, CefRefPtr<Host>(this), callback, path));
    });
    return true;
}

void Host::OnDownloadUpdated(CefRefPtr<CefBrowser>, CefRefPtr<CefDownloadItem> item, CefRefPtr<CefDownloadItemCallback>) {
    // Only of the one that is being saved, and only once the user has said where.
    if (!saving_ || saving_->download != item->GetId() || saving_->name.empty()) return;
    if (item->IsComplete()) Tell("saved:" + CefString(saving_->name.u16string()).ToString());
    else if (item->IsCanceled() || item->IsInterrupted()) Tell("failed");
}

void Host::Tell(const std::string& what) {
    if (saving_ && saving_->frame) Reply(saving_->frame, saving_->number, what.c_str());
    saving_.reset();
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
