// The desktop program of CapFrameX 2.0 on Windows (UI plan 6.2a): a DLL that CEF's bootstrap loads, since only that program can
// switch the sandbox on. The bootstrap is installed as CapFrameX.exe and this as CapFrameX.dll beside it.
#include <windows.h>
#include <commctrl.h>
#include <shellapi.h>
#include <shlobj_core.h>
#include <shobjidl_core.h>

#include <algorithm>
#include <cstdio>
#include <functional>
#include <mutex>
#include <thread>
#include <vector>

#include "../cef_app.h"
#include "../rules.h"
#include "file_manager.h"
#include "cef_sandbox_win.h"
#include "loopback_health.h"
#include "windows/installation.h"
#include "windows/repairs.h"
#include "windows/task_starter.h"
#ifdef CX_HOST_MEASURE
#include "measure.h"
#endif

extern "C" IMAGE_DOS_HEADER __ImageBase;

namespace {

using namespace cx;

// What this program ends with where no window came. Not the service's codes: nobody reads these but people.
constexpr int kNoSandbox = 10;
constexpr int kForeignCef = 11;
constexpr int kNoFolders = 12;
constexpr int kNoPage = 13;

// A line per event, for people. No address and no token gets here: whoever calls it says what happened in fixed words and numbers.
class Log {
public:
    explicit Log(std::filesystem::path path) : path_(std::move(path)) {}
    void Say(const std::string& what) {
        const std::scoped_lock lock(gate_);
        FILE* file = nullptr;
        if (_wfopen_s(&file, path_.c_str(), L"ab") != 0 || file == nullptr) return;
        SYSTEMTIME now;
        GetLocalTime(&now);
        std::fprintf(file, "%04d-%02d-%02d %02d:%02d:%02d.%03d %s\r\n", now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond, now.wMilliseconds, what.c_str());
        std::fclose(file);
    }

private:
    std::filesystem::path path_;
    std::mutex gate_;
};

std::filesystem::path OwnFolder() {
    std::wstring path(MAX_PATH, L'\0');
    for (;;) {
        const DWORD length = GetModuleFileNameW(reinterpret_cast<HMODULE>(&__ImageBase), path.data(), static_cast<DWORD>(path.size()));
        if (length < path.size()) return std::filesystem::path(path.substr(0, length)).parent_path();
        path.resize(path.size() * 2);
    }
}

std::vector<std::wstring> Arguments() {
    int count = 0;
    wchar_t** const list = CommandLineToArgvW(GetCommandLineW(), &count);
    std::vector<std::wstring> arguments(list, list + count);
    LocalFree(list);
    return arguments;
}

// The file it was started with, by a double click on one.
std::optional<std::filesystem::path> FileAskedFor(const std::vector<std::wstring>& arguments) {
    std::error_code error;
    return host::FileAmong({arguments.begin() + (arguments.empty() ? 0 : 1), arguments.end()}, std::filesystem::current_path(error));
}

// The one switch there is.
std::optional<host::Mode> ModeAskedFor(const std::vector<std::wstring>& arguments) {
    constexpr std::wstring_view name = L"--mode=";
    for (const auto& argument : arguments) {
        if (!argument.starts_with(name)) continue;
        std::string mode;
        for (const wchar_t c : std::wstring_view(argument).substr(name.size())) mode += c < 0x80 ? static_cast<char>(c) : '?';
        if (const auto known = host::ParseMode(mode)) return known;
    }
    return std::nullopt;
}

#ifndef CX_HOST_MEASURE
void OpenLink(const std::string& address) {
    // One of the list in rules.cpp, so there is nothing in it a shell could take for something else.
    const std::wstring wide(address.begin(), address.end());
    ShellExecuteW(nullptr, L"open", wide.c_str(), nullptr, nullptr, SW_SHOWNORMAL);
}

host::Outcome RepairBy(service::Repair what, const service::Installation& installation, HWND window) {
    if (what == service::Repair::RegisterTask) {
        switch (service::SetUpTask(installation, window)) {
            case service::TaskSetUp::Done: return host::Outcome::Done;
            case service::TaskSetUp::Cancelled: return host::Outcome::Cancelled;
            case service::TaskSetUp::Refused: return host::Outcome::Refused;
            case service::TaskSetUp::Failed: return host::Outcome::Failed;
        }
    }
    if (what == service::Repair::ChooseAnotherPort) {
        const auto port = service::FindFreePort();
        return port && service::ChoosePort(*port) ? host::Outcome::Done : host::Outcome::Failed;
    }
    const auto log = service::FindLog(installation);
    return log && host::ShowFile(*log) ? host::Outcome::Done : host::Outcome::Failed;
}
#endif

// Chromium takes many seconds to end on a busy PC. In some of them it takes the call of a second start and forgets it: that one is told that the first has
// heard it, and there is no window. So the first answers by an event of its own.
class Heard {
public:
    explicit Heard(const std::filesystem::path& own)
        : event_(CreateEventW(nullptr, FALSE, FALSE, (L"Local\\CapFrameX.Desktop.Heard." + std::to_wstring(std::hash<std::wstring>{}(own.wstring()))).c_str())) {
        if (event_) ResetEvent(event_);
    }
    ~Heard() { if (event_) CloseHandle(event_); }
    Heard(const Heard&) = delete;
    Heard& operator=(const Heard&) = delete;

    void Say() const { if (event_) SetEvent(event_); }
    bool Wait() const { return !event_ || WaitForSingleObject(event_, 2000) == WAIT_OBJECT_0; }

private:
    HANDLE event_;
};

// Since when a window is being tried for, handed from each start to the next.
constexpr wchar_t kSince[] = L"CAPFRAMEX_DESKTOP_SINCE";

// Once more as this one was started, after a pause, and for a minute in all. A program of its own each time, since CEF can be started only once in one.
bool StartAgain() {
    const ULONGLONG now = GetTickCount64();
    wchar_t text[24]{};
    const bool known = GetEnvironmentVariableW(kSince, text, 24) != 0;
    const ULONGLONG since = known ? _wcstoui64(text, nullptr, 10) : now;
    if (now - since > 60'000) return false;
    // At first the other one may be gone any moment.
    Sleep(static_cast<DWORD>(std::min<ULONGLONG>(250 + (now - since) / 10, 2'000)));
    SetEnvironmentVariableW(kSince, std::to_wstring(since).c_str());

    std::wstring program(32768, L'\0'), line = GetCommandLineW();
    program.resize(GetModuleFileNameW(nullptr, program.data(), static_cast<DWORD>(program.size())));
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(program.c_str(), line.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &startup, &process)) return false;
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return true;
}

// What the taskbar sends for the menu; it is in no header.
constexpr UINT kMenuFromTheTaskbar = 0x0313;

// The menu every window has. CEF makes a window without a frame without it (no WS_SYSMENU). It gets one for as long as the menu is open, and is otherwise left as
// CEF made it.
class WithMenu {
public:
    explicit WithMenu(HWND window) : window_(window), style_(GetWindowLongPtrW(window, GWL_STYLE)) { SetWindowLongPtrW(window_, GWL_STYLE, style_ | WS_SYSMENU); }
    // The rest of the style may have changed meanwhile, and the window may be gone.
    ~WithMenu() { if (IsWindow(window_)) SetWindowLongPtrW(window_, GWL_STYLE, (GetWindowLongPtrW(window_, GWL_STYLE) & ~static_cast<LONG_PTR>(WS_SYSMENU)) | (style_ & WS_SYSMENU)); }
    WithMenu(const WithMenu&) = delete;
    WithMenu& operator=(const WithMenu&) = delete;

private:
    HWND window_;
    LONG_PTR style_;
};

void ShowMenu(HWND window, const POINT* mouse = nullptr) {
    const WithMenu lent(window);
    int command = 0;
    if (const HMENU menu = GetSystemMenu(window, FALSE)) {
        const bool maximised = IsZoomed(window) != FALSE;
        for (const auto& [item, there] : {std::pair{SC_RESTORE, maximised}, std::pair{SC_MOVE, !maximised}, std::pair{SC_SIZE, !maximised}, std::pair{SC_MINIMIZE, true},
                                          std::pair{SC_MAXIMIZE, !maximised}, std::pair{SC_CLOSE, true}})
            EnableMenuItem(menu, item, MF_BYCOMMAND | (there ? MF_ENABLED : MF_GRAYED));
        SetMenuDefaultItem(menu, SC_CLOSE, FALSE);
        POINT corner{};
        ClientToScreen(window, &corner);
        // To the right of the corner, also where the user has other menus open to the left (SM_MENUDROPALIGNMENT): this one would be beside the window.
        const auto at = mouse ? *mouse : corner;
        // CEF goes on behind it, as behind the menu Chromium opens: or a second start would not be heard as long as it is open.
        CefSetNestableTasksAllowed(true);
        command = TrackPopupMenu(menu, TPM_RETURNCMD | (mouse && GetSystemMetrics(SM_MENUDROPALIGNMENT) ? TPM_RIGHTALIGN : TPM_LEFTALIGN), at.x, at.y, 0, window, nullptr);
    }
    CefSetNestableTasksAllowed(false);
    if (command != 0) PostMessageW(window, WM_SYSCOMMAND, static_cast<WPARAM>(command), 0);
}

// What CEF's window leaves out. It says nothing at the end of the session, and Windows would end the program in the middle of what it writes. Closed as by
// its button, it needs a third of a second of the five Windows gives. And nothing comes of Alt + Space: that arrives here as a character, while an accelerator
// of CEF never hears of it.
LRESULT CALLBACK Besides(HWND window, UINT message, WPARAM w, LPARAM l, UINT_PTR, DWORD_PTR) {
    if (message == WM_ENDSESSION && w != FALSE) PostMessageW(window, WM_CLOSE, 0, 0);
    // The menu has a loop of its own and outlives its window: nothing of CEF's would go on, and the program never end.
    if (message == WM_CLOSE) EndMenu();
    if (message == WM_SYSCHAR && w == L' ') {
        ShowMenu(window);
        return 0;
    }
    // The other two ways to it: from the taskbar,
    if (message == kMenuFromTheTaskbar) {
        const POINT mouse{static_cast<short>(LOWORD(l)), static_cast<short>(HIWORD(l))};
        ShowMenu(window, &mouse);
        return 0;
    }
    // and by a right click on the title bar, which the page draws and names. The press goes to a window of Chromium's that lies over all of this one, and only
    // the release comes here, since Chromium takes the mouse for this window. So it is Chromium that knows of both, and it opens the menu if there is one.
    if (message == WM_RBUTTONUP) {
        const WithMenu lent(window);
        return DefSubclassProc(window, message, w, l);
    }
    return DefSubclassProc(window, message, w, l);
}

// Asked for by the user: started, started once more, or by the icon of the service. The menu of the window has had its time; and a dialog over the window is what
// goes on, while the window itself takes nothing as long as that is open.
host::Front Raise(CefWindowHandle window, bool onceMore) {
    EndMenu();
    // Not by GetLastActivePopup, which knows nothing of a dialog that runs on a thread of its own.
    HWND first = window;
    for (HWND over = window; over && !IsWindowEnabled(first) && (over = GetWindow(over, GW_ENABLEDPOPUP)) != nullptr && over != first;) first = over;
    SetForegroundWindow(first);
    DWORD owner = 0;
    GetWindowThreadProcessId(GetForegroundWindow(), &owner);
    if (owner == GetCurrentProcessId()) return host::Front::Yes;
    // Windows lets nobody take the keyboard but whom the last click was for, and that word may be void by now: the window only blinks in the taskbar, somewhere
    // behind the others. At its first start that is right, since that takes a while and the user may have gone on, with a game even. Asked for once more it is there
    // at once, and may lie over them with all that is over it. It does not stay there when the user goes on elsewhere.
    if (!onceMore) return host::Front::No;
    for (const HWND after : {HWND_TOPMOST, HWND_NOTOPMOST}) SetWindowPos(window, after, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    return host::Front::OverTheOthers;
}

void Dress(CefWindowHandle window) {
    SetWindowSubclass(window, Besides, 1, 0);
    const auto module = reinterpret_cast<HINSTANCE>(&__ImageBase);
    for (const auto& [kind, metric] : {std::pair{ICON_BIG, SM_CXICON}, std::pair{ICON_SMALL, SM_CXSMICON}}) {
        const int size = GetSystemMetricsForDpi(metric, GetDpiForWindow(window));
        if (const HANDLE icon = LoadImageW(module, MAKEINTRESOURCEW(1), IMAGE_ICON, size, size, LR_SHARED)) SendMessageW(window, WM_SETICON, static_cast<WPARAM>(kind), reinterpret_cast<LPARAM>(icon));
    }
}

// Started by "Run as administrator", where the user has rights without that as well. A browser has no use for them.
bool HasMoreRightsThanItNeeds() {
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return false;
    TOKEN_ELEVATION_TYPE type = TokenElevationTypeDefault;
    DWORD size = sizeof(type);
    const bool known = GetTokenInformation(token, TokenElevationType, &type, sizeof(type), &size) != FALSE;
    CloseHandle(token);
    return known && type == TokenElevationTypeFull;
}

int Complain(const wchar_t* text, int code) {
    MessageBoxW(nullptr, text, L"CapFrameX", MB_OK | MB_ICONWARNING);
    return code;
}

// Where somebody else holds the browser's files, it stands still for ever: without a window, or with an empty one that cannot be closed. Seen once in some
// hundred starts, right after the one before had been killed, and whenever the files are held on purpose. Nobody is left waiting for that.
void WatchForThePage(CefRefPtr<host::Host> window, std::shared_ptr<Log> log) {
    std::thread([window = std::move(window), log = std::move(log)] {
        for (int i = 0; i < 200; ++i) {
            if (!window->StillOpening()) return;
            std::this_thread::sleep_for(std::chrono::milliseconds(100));
        }
        log->Say("no page after 20 s");
        Complain(L"CapFrameX could not open its window: its files are in use. Please start it again.", 0);
        TerminateProcess(GetCurrentProcess(), kNoPage);
    }).detach();
}

// There is no browser in this process. Nobody is left without a window and without a word.
int WithoutBrowser(int code, const Heard& heard, Log& log) {
    const std::string number = " (code " + std::to_string(code) + ")";
    if (code == CEF_RESULT_CODE_NORMAL_EXIT_PROCESS_NOTIFIED && heard.Wait()) {
        log.Say("the one that runs has come forward" + number);
        return code;
    }
    // Another one takes the call and forgets it, or takes none any more and still has the browser's files. Both are over when it has ended.
    if (code == CEF_RESULT_CODE_NORMAL_EXIT_PROCESS_NOTIFIED || code == CEF_RESULT_CODE_PROFILE_IN_USE) {
        log.Say("another one is still ending" + number);
        if (StartAgain()) return code;
        log.Say("given up" + number);
        return Complain(L"CapFrameX could not open its window: another CapFrameX is still ending, or its files are in use. Please start it again.", code);
    }
    log.Say("the browser did not start" + number);
    return Complain((L"The browser of CapFrameX did not start (code " + std::to_wstring(code) + L"). Please start it again, and repair the installation if that does not help.").c_str(), code);
}

}  // namespace

CEF_BOOTSTRAP_EXPORT int RunWinMain(HINSTANCE instance, LPWSTR, int, void* sandbox, cef_version_info_t* version) {
    const CefMainArgs arguments(instance);
    // Each of the other processes is this program as well and ends here.
    if (const int code = CefExecuteProcess(arguments, new host::App(), sandbox); code >= 0) return code;

    // The page talks to a service with administrator rights: not without a sandbox, and not with a CEF from elsewhere. The bootstrap can
    // fetch and share one, if somebody gives it a configuration; ours has none.
    if (sandbox == nullptr) return Complain(L"The sandbox of the browser is not available. Repair the installation.", kNoSandbox);
    if (version == nullptr || version->size < CEF_VERSION_INFO_SIZE_WITH_INSTALLER_ERROR || version->libcef_path != nullptr || version->installer_error_code != 0)
        return Complain(L"This is not the browser CapFrameX was installed with. Repair the installation.", kForeignCef);
    if (HasMoreRightsThanItNeeds()) return Complain(L"The window of CapFrameX needs no administrator rights. Please start it without them.", 0);

    const auto given = Arguments();
    const auto folder = OwnFolder();
    auto installation = service::Installation::Of(folder);
    auto config = std::make_shared<host::PageConfig>();
    host::Settings settings;
    settings.mode = ModeAskedFor(given);
    if (settings.mode) config->mode = host::NameOf(*settings.mode);
    if (auto file = FileAskedFor(given)) config->Open(std::move(*file));
    settings.config = config;
    if (!installation) return Complain(L"Windows does not say where the files of this user are.", kNoFolders);

    auto own = installation->runtime.parent_path();
#ifdef CX_HOST_MEASURE
    const host::Measure measure(given);
    if (!measure.serviceFolder.empty()) installation = service::Installation::WithService(measure.serviceFolder);
    if (!measure.own.empty()) own = measure.own;
#endif
    std::error_code error;
    std::filesystem::create_directories(own / "Logs", error);
    std::filesystem::create_directories(own / "Browser", error);

    const auto log = std::make_shared<Log>(own / "Logs" / "CapFrameX.Desktop.log");
    log->Say("started");
    settings.say = [log](const std::string& what) { log->Say(what); };
#ifdef CX_HOST_MEASURE
    // A script tries every way out here, and none of them ends in the browser of whoever measures.
    settings.open = [log](const std::string& address) { log->Say("to the system's browser: " + address); };
#else
    settings.open = OpenLink;
#endif
    settings.dress = Dress;
    settings.raise = Raise;
    settings.placements = own / "CapFrameX.Window.txt";
    settings.ask = [config](const std::string& path) {
        const auto endpoint = config->Endpoint();
        return endpoint ? service::AskService(*endpoint, path) : std::nullopt;
    };
    settings.choose = [](CefWindowHandle window, host::Purpose purpose, const std::filesystem::path& from) {
        return host::ChooseFolder(window, purpose == host::Purpose::Captures ? L"Choose the capture folder" : L"Choose a folder to import captures from", from);
    };
    settings.saveAs = [](CefWindowHandle window, const std::filesystem::path& name, std::string_view ending) { return host::ChooseWhereToSave(window, name.wstring(), std::wstring(ending.begin(), ending.end())); };
    settings.endChoosing = host::EndChoosing;
#ifdef CX_HOST_MEASURE
    if (measure.stubborn) settings.endChoosing = [] {};
#endif
    settings.endOfLog = [installation = *installation] { return service::EndOfLog(installation); };
#ifdef CX_HOST_MEASURE
    // Neither a window of the Explorer nor a question of Windows, and nothing is changed on the PC of whoever measures.
    settings.show = [log](const std::filesystem::path& path, bool folder) {
        const auto name = path.filename().u8string();
        log->Say("to the file manager: " + std::string(name.begin(), name.end()));
        return host::IsShowable(path, folder);
    };
    settings.repair = [log, outcome = measure.repair](service::Repair what, CefWindowHandle) {
        log->Say("to Windows: " + std::string(service::NameOf(what)));
        return outcome;
    };
#else
    settings.show = [](const std::filesystem::path& path, bool folder) { return folder ? host::ShowFolder(path) : host::ShowFile(path); };
    settings.repair = [installation = *installation](service::Repair what, CefWindowHandle window) { return RepairBy(what, installation, window); };
#endif
    const auto heard = std::make_shared<Heard>(own);
    settings.heard = [heard] { heard->Say(); };
#ifdef CX_HOST_MEASURE
    if (measure.deaf) settings.heard = nullptr;
#endif
    settings.find = [installation = *installation
#ifdef CX_HOST_MEASURE
                     , measure
#endif
    ](service::Clock& clock, const service::Tell& tell) {
        service::RuntimeFolder files(installation.runtime);
        service::LoopbackHealth health;
#ifdef CX_HOST_MEASURE
        if (measure.direct) {
            host::DirectStarter direct(installation.starter);
            return service::ServiceLink(files, direct, health, clock).Connect({}, tell);
        }
#endif
        service::TaskStarter starter(installation.starter);
        return service::ServiceLink(files, starter, health, clock).Connect({}, tell);
    };
    settings.exited = [installation = *installation] { return service::RuntimeFolder(installation.runtime).WasExited(); };
    settings.another = [installation = *installation](const std::optional<service::Endpoint>& known) {
        service::RuntimeFolder files(installation.runtime);
        service::TaskStarter starter(installation.starter);
        service::LoopbackHealth health;
        service::SteadyClock clock;
        return service::ServiceLink(files, starter, health, clock).AnotherThan(known);
    };

    CefSettings cef;
    // Nobody but this code says how the browser behaves: no switch from the command line, no debugging port.
#ifndef CX_HOST_MEASURE
    cef.command_line_args_disabled = true;
#endif
    cef.remote_debugging_port = 0;
    CefString(&cef.root_cache_path) = (own / "Browser").wstring();
    CefString(&cef.cache_path) = (own / "Browser" / "Default").wstring();
    CefString(&cef.log_file) = (own / "Logs" / "CapFrameX.Browser.log").wstring();
    CefString(&cef.locale) = "en-US";
    cef.log_severity = LOGSEVERITY_ERROR;

    SetCurrentProcessExplicitAppUserModelID(L"CapFrameX.Desktop");

    const CefRefPtr<host::Host> window = new host::Host(std::move(settings));
    const CefRefPtr<host::App> app = new host::App(window, folder / "ui", config);
    if (!CefInitialize(arguments, cef, app, sandbox)) return WithoutBrowser(CefGetExitCode(), *heard, *log);
    SetEnvironmentVariableW(kSince, nullptr);

    WatchForThePage(window, log);
    CefRunMessageLoop();
    const bool atRest = window->End();
    CefShutdown();
    if (!atRest) {
        log->Say("ended with a question of Windows still open");
        TerminateProcess(GetCurrentProcess(), 0);
    }
    log->Say("ended");
    return 0;
}
