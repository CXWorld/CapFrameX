// Starts the CapFrameX service for its scheduled task (Windows service plan 2.2).
//
// The task runs with administrator rights and asks nobody, and it hands over the variables of the user, which any of his programs
// can set. .NET, Windows and the service itself take from some of them what code they load. So this program stands in between: it
// builds the service's environment from what Windows says, starts the service beside it without a window, waits for it and ends with
// its exit code.
//
// It takes no orders. It has no command line, reads no file and knows one program: the one of this name in its own folder.

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <initguid.h>
#include <knownfolders.h>
#include <userenv.h>

#include <map>
#include <string>

namespace {

constexpr wchar_t kService[] = L"CapFrameX.Service.Windows.exe";
constexpr wchar_t kArguments[] = L" --background";
constexpr wchar_t kPort[] = L"CAPFRAMEX_SERVICE_PORT";

// What this program ends with where there is no exit code of the service. The same numbers are in ServiceExitCode, which the
// frontend reads them by.
constexpr int kServiceMissing = 100;
constexpr int kNotStarted = 101;
constexpr int kNeedsAdministrator = 102;

struct IgnoringCase {
    bool operator()(const std::wstring& a, const std::wstring& b) const {
        return CompareStringOrdinal(a.c_str(), -1, b.c_str(), -1, TRUE) == CSTR_LESS_THAN;
    }
};

// The order CreateProcess wants a block in.
using Variables = std::map<std::wstring, std::wstring, IgnoringCase>;

Variables Read(const wchar_t* block) {
    Variables variables;
    for (const wchar_t* entry = block; *entry != L'\0'; entry += wcslen(entry) + 1) {
        const std::wstring text(entry);
        // The first character may be '=': the current folder of a drive, which nobody needs.
        if (const size_t end = text.find(L'=', 1); text[0] != L'=' && end != std::wstring::npos)
            variables[text.substr(0, end)] = text.substr(end + 1);
    }
    return variables;
}

// The one variable that comes through, and only as a number: where the service listens. It decides nothing but that, and the
// service says itself which port it took.
std::wstring PortAskedFor() {
    wchar_t text[6]{};
    const DWORD length = GetEnvironmentVariableW(kPort, text, ARRAYSIZE(text));
    if (length == 0 || length >= ARRAYSIZE(text)) return {};
    int port = 0;
    for (DWORD i = 0; i < length; ++i) {
        if (text[i] < L'0' || text[i] > L'9') return {};
        port = port * 10 + (text[i] - L'0');
    }
    return port >= 1 && port <= 65535 ? std::to_wstring(port) : std::wstring();
}

void ForgetEnvironment() {
    wchar_t* const block = GetEnvironmentStringsW();
    if (block == nullptr) return;
    for (const auto& [name, value] : Read(block)) SetEnvironmentVariableW(name.c_str(), nullptr);
    FreeEnvironmentStringsW(block);
}

// A folder of the user, from his profile and not from a variable. Shell32 is loaded here and not with the program: it looks at the
// environment, which is clean by now.
std::wstring UserFolder(const GUID& id) {
    using Ask = HRESULT(WINAPI*)(const GUID&, DWORD, HANDLE, wchar_t**);
    static const HMODULE shell = LoadLibraryExW(L"shell32.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    static const auto ask = shell != nullptr ? reinterpret_cast<Ask>(GetProcAddress(shell, "SHGetKnownFolderPath")) : nullptr;
    wchar_t* path = nullptr;
    // Not freed: that would take one more library, for a few bytes in a program that waits from here on.
    return ask != nullptr && SUCCEEDED(ask(id, 0, nullptr, &path)) && path != nullptr ? std::wstring(path) : std::wstring();
}

// The service's environment, built and not filtered: no list of names that do harm is ever complete.
//
// It begins with the system's own variables, which only administrators can set. CreateEnvironmentBlock takes %SystemRoot% and
// %SystemDrive% for them from whoever calls it, so both are set from what the kernel says first. This program forgets all its own before
// that, in case a version of Windows takes more: with the one of 2026 those two are all.
bool BuildEnvironment(std::wstring& result) {
    const std::wstring port = PortAskedFor();
    ForgetEnvironment();

    wchar_t windows[MAX_PATH]{};
    const UINT length = GetSystemWindowsDirectoryW(windows, ARRAYSIZE(windows));
    if (length < 3 || length >= ARRAYSIZE(windows)) return false;
    const std::wstring root(windows);
    SetEnvironmentVariableW(L"SystemRoot", root.c_str());
    SetEnvironmentVariableW(L"SystemDrive", root.substr(0, 2).c_str());

    void* system = nullptr;
    if (!CreateEnvironmentBlock(&system, nullptr, FALSE)) return false;
    Variables variables = Read(static_cast<const wchar_t*>(system));
    DestroyEnvironmentBlock(system);

    // What Windows is asked below, it answers with the help of these.
    for (const auto& [name, value] : variables) SetEnvironmentVariableW(name.c_str(), value.c_str());

    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return false;
    wchar_t profile[MAX_PATH]{};
    DWORD size = ARRAYSIZE(profile);
    const bool known = GetUserProfileDirectoryW(token, profile, &size) != FALSE;
    CloseHandle(token);
    if (!known) return false;
    SetEnvironmentVariableW(L"USERPROFILE", profile);

    const std::wstring roaming = UserFolder(FOLDERID_RoamingAppData);
    const std::wstring local = UserFolder(FOLDERID_LocalAppData);
    if (roaming.empty() || local.empty()) return false;

    // The user, whom the system's block takes for SYSTEM.
    wchar_t user[256 + 1]{};
    size = ARRAYSIZE(user);
    if (GetUserNameW(user, &size)) variables[L"USERNAME"] = user;
    variables[L"USERPROFILE"] = profile;
    variables[L"APPDATA"] = roaming;
    variables[L"LOCALAPPDATA"] = local;
    // Where the overlay writes its logs, and where the user looks for them. Nothing of the service loads anything from there.
    variables[L"TEMP"] = local + L"\\Temp";
    variables[L"TMP"] = local + L"\\Temp";
    // Not the system's own: programs add folders to it, some of which anybody can write to. What the service loads lies beside it or in
    // the first of these.
    variables[L"PATH"] = root + L"\\System32;" + root + L";" + root + L"\\System32\\Wbem";
    if (!port.empty()) variables[kPort] = port;

    result.clear();
    for (const auto& [name, value] : variables) {
        result += name;
        result += L'=';
        result += value;
        result += L'\0';
    }
    result += L'\0';
    return true;
}

std::wstring OwnFolder() {
    std::wstring path(MAX_PATH, L'\0');
    for (;;) {
        const DWORD length = GetModuleFileNameW(nullptr, path.data(), static_cast<DWORD>(path.size()));
        if (length == 0) return {};
        if (length < path.size()) {
            path.resize(length);
            break;
        }
        path.resize(path.size() * 2);
    }
    const size_t end = path.find_last_of(L'\\');
    return end == std::wstring::npos ? std::wstring() : path.substr(0, end);
}

bool Start(const std::wstring& program, const std::wstring& folder, std::wstring& environment, DWORD flags, PROCESS_INFORMATION& process) {
    std::wstring commandLine = L"\"" + program + L"\"" + kArguments;
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    // FALSE: whatever handles this program was started with, the service gets none of them.
    return CreateProcessW(program.c_str(), commandLine.data(), nullptr, nullptr, FALSE,
                          CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT | CREATE_DEFAULT_ERROR_MODE | flags,
                          environment.data(), folder.c_str(), &startup, &process) != FALSE;
}

int Run() {
    const std::wstring folder = OwnFolder();
    if (folder.empty()) return kNotStarted;
    const std::wstring program = folder + L"\\" + kService;
    if (const DWORD attributes = GetFileAttributesW(program.c_str());
        attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
        return kServiceMissing;
    SetCurrentDirectoryW(folder.c_str());

    std::wstring environment;
    if (!BuildEnvironment(environment)) return kNotStarted;

    // The Task Scheduler puts this program into a job. The service leaves it where the job allows that, so that it does not end with
    // whoever ends this program or the task: it has a capture to write and a driver to give back, and ends by itself.
    PROCESS_INFORMATION process{};
    bool started = Start(program, folder, environment, CREATE_BREAKAWAY_FROM_JOB, process);
    if (!started && GetLastError() == ERROR_ACCESS_DENIED) started = Start(program, folder, environment, 0, process);
    if (!started) return GetLastError() == ERROR_ELEVATION_REQUIRED ? kNeedsAdministrator : kNotStarted;
    CloseHandle(process.hThread);

    // As long as the service runs, so does the task: a second one is not started.
    WaitForSingleObject(process.hProcess, INFINITE);
    DWORD code = kNotStarted;
    GetExitCodeProcess(process.hProcess, &code);
    CloseHandle(process.hProcess);
    return static_cast<int>(code);
}

}  // namespace

int WINAPI wWinMain(_In_ HINSTANCE, _In_opt_ HINSTANCE, _In_ PWSTR, _In_ int) {
    // Libraries from the system's folder alone, also those that others load. The imports of this program itself are bound the same way
    // by the linker (/DEPENDENTLOADFLAG).
    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32);
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOOPENFILEERRORBOX);
    try {
        return Run();
    } catch (...) {
        return kNotStarted;
    }
}
