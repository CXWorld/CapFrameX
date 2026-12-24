#include "repairs.h"

#include <winsock2.h>
#include <shellapi.h>

#include <algorithm>
#include <fstream>
#include <iterator>
#include <string>

namespace cx::service {
namespace {

// The service's names and numbers; a test compares them with its sources.
constexpr DWORD kAutostartRefused = 5;
constexpr wchar_t kService[] = L"CapFrameX.Service.Windows.exe";
constexpr wchar_t kRegister[] = L"--register-task";
constexpr wchar_t kPortVariable[] = L"CAPFRAMEX_SERVICE_PORT";
constexpr wchar_t kLog[] = L"CapFrameX.Service.log";
constexpr std::uint16_t kDefaultPort = 17337;

bool IsFree(std::uint16_t port) {
    const SOCKET socket = ::socket(AF_INET, SOCK_STREAM, 0);
    if (socket == INVALID_SOCKET) return false;
    sockaddr_in address{};
    address.sin_family = AF_INET;
    address.sin_port = htons(port);
    address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    // Not beside somebody who shares his: that one would get the page's token.
    const int alone = 1;
    setsockopt(socket, SOL_SOCKET, SO_EXCLUSIVEADDRUSE, reinterpret_cast<const char*>(&alone), sizeof(alone));
    const bool free = bind(socket, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == 0;
    closesocket(socket);
    return free;
}

}  // namespace

TaskSetUp TaskSetUpBy(DWORD exitCode) { return exitCode == 0 ? TaskSetUp::Done : exitCode == kAutostartRefused ? TaskSetUp::Refused : TaskSetUp::Failed; }

TaskSetUp SetUpTask(const Installation& installation, HWND window) {
    const auto program = installation.service / kService;
    SHELLEXECUTEINFOW start{};
    start.cbSize = sizeof(start);
    start.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC | SEE_MASK_FLAG_NO_UI;
    start.hwnd = window;
    start.lpVerb = L"runas";
    start.lpFile = program.c_str();
    start.lpParameters = kRegister;
    start.lpDirectory = installation.service.c_str();
    start.nShow = SW_HIDE;
    if (!ShellExecuteExW(&start) || start.hProcess == nullptr) return GetLastError() == ERROR_CANCELLED ? TaskSetUp::Cancelled : TaskSetUp::Failed;
    DWORD code = ERROR_TIMEOUT;
    if (WaitForSingleObject(start.hProcess, 60'000) == WAIT_OBJECT_0) GetExitCodeProcess(start.hProcess, &code);
    CloseHandle(start.hProcess);
    return TaskSetUpBy(code);
}

std::optional<std::uint16_t> FindFreePort() {
    WSADATA data;
    if (WSAStartup(MAKEWORD(2, 2), &data) != 0) return std::nullopt;
    std::optional<std::uint16_t> found;
    for (std::uint16_t port = kDefaultPort + 1; port < kDefaultPort + 100 && !found; ++port)
        if (IsFree(port)) found = port;
    WSACleanup();
    return found;
}

bool ChoosePort(std::uint16_t port, HKEY environment) {
    const auto text = std::to_wstring(port);
    return RegSetValueExW(environment, kPortVariable, 0, REG_SZ, reinterpret_cast<const BYTE*>(text.c_str()), static_cast<DWORD>((text.size() + 1) * sizeof(wchar_t))) == ERROR_SUCCESS;
}

bool ChoosePort(std::uint16_t port) {
    HKEY environment = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Environment", 0, KEY_SET_VALUE, &environment) != ERROR_SUCCESS) return false;
    const bool chosen = ChoosePort(port, environment);
    RegCloseKey(environment);
    // Whoever starts programs reads the variables anew.
    if (chosen) SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, 0, reinterpret_cast<LPARAM>(L"Environment"), SMTO_ABORTIFHUNG, 2000, nullptr);
    return chosen;
}

std::optional<std::filesystem::path> FindLog(const Installation& installation) {
    const auto log = installation.runtime.parent_path() / "Logs" / kLog;
    std::error_code error;
    return std::filesystem::is_regular_file(log, error) ? std::optional(log) : std::nullopt;
}

std::optional<std::string> EndOfLog(const Installation& installation) {
    constexpr std::streamoff most = 6000;
    const auto log = FindLog(installation);
    std::ifstream stream(log.value_or(std::filesystem::path()), std::ios::binary | std::ios::ate);
    if (!log || !stream) return std::nullopt;
    const std::streamoff size = stream.tellg();
    stream.seekg(std::max<std::streamoff>(0, size - most));
    std::string text(std::istreambuf_iterator<char>(stream), {});
    // Not the rest of a line, which might begin in the middle of a letter.
    if (size > most) text.erase(0, std::min(text.find('\n'), text.size() - 1) + 1);
    const auto last = text.find_last_not_of("\r\n ");
    if (last == std::string::npos) return std::nullopt;
    text.erase(last + 1);
    return text;
}

}  // namespace cx::service
