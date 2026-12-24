// The parts that talk to Windows: the request to a server the test plays, the Task Scheduler with what every Windows has, the folders
// of an installation, the repairs up to where they would change something. Nothing is registered, started, opened or changed: the user's variables
// are played by a file of their own.
#include <winsock2.h>
#include <windows.h>
#include <objbase.h>

#include <atomic>
#include <filesystem>
#include <fstream>
#include <functional>
#include <mutex>
#include <string>
#include <thread>

#include "check.h"
#include "loopback_health.h"
#include "source.h"
#include "windows/file_manager.h"
#include "windows/installation.h"
#include "windows/repairs.h"
#include "windows/task_starter.h"

using namespace cx::service;

namespace {

const std::string kToken = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdE";
const std::string kHealthy = "{\"status\":\"Healthy\",\"service\":\"CapFrameX.Service\",\"timestamp\":\"2026-12-23T12:00:00Z\"}";

// Answers every request with the same text and keeps what was asked.
class Server {
public:
    explicit Server(std::string answer, DWORD delay = 0) : answer_(std::move(answer)), delay_(delay) {
        socket_ = socket(AF_INET, SOCK_STREAM, 0);
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        bind(socket_, reinterpret_cast<sockaddr*>(&address), sizeof(address));
        int size = sizeof(address);
        getsockname(socket_, reinterpret_cast<sockaddr*>(&address), &size);
        port_ = ntohs(address.sin_port);
        listen(socket_, 5);
        thread_ = std::thread([this] {
            for (;;) {
                const SOCKET caller = accept(socket_, nullptr, nullptr);
                if (caller == INVALID_SOCKET) return;
                std::string request;
                char part[2048];
                while (request.find("\r\n\r\n") == std::string::npos) {
                    const int read = recv(caller, part, sizeof(part), 0);
                    if (read <= 0) break;
                    request.append(part, static_cast<std::size_t>(read));
                }
                {
                    const std::scoped_lock lock(gate_);
                    asked_ += request;
                    count_++;
                }
                Sleep(delay_);
                send(caller, answer_.data(), static_cast<int>(answer_.size()), 0);
                shutdown(caller, SD_SEND);
                closesocket(caller);
            }
        });
    }
    ~Server() {
        closesocket(socket_);
        thread_.join();
    }
    Endpoint At() const { return Endpoint{port_, *Token::Parse(kToken)}; }
    std::string Asked() { const std::scoped_lock lock(gate_); return asked_; }
    int Count() { const std::scoped_lock lock(gate_); return count_; }

private:
    std::string answer_;
    DWORD delay_;
    SOCKET socket_ = INVALID_SOCKET;
    std::uint16_t port_ = 0;
    std::mutex gate_;
    std::string asked_;
    int count_ = 0;
    std::thread thread_;
};

std::string Http(const std::string& status, const std::string& body, const std::string& more = {}) {
    return "HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nConnection: close\r\n" + more + "Content-Length: " + std::to_string(body.size()) + "\r\n\r\n" + body;
}

void AsksTheService() {
    LoopbackHealth health;
    Server service(Http("200 OK", kHealthy));
    CHECK(health.Answers(service.At()));
    const auto asked = service.Asked();
    CHECK(asked.starts_with("GET /api/health HTTP/1.1\r\n"));
    CHECK(asked.find("\r\nX-CapFrameX-Token: " + kToken + "\r\n") != std::string::npos);
    // The guard refuses a foreign Origin and any other Host.
    CHECK(asked.find("\r\nHost: 127.0.0.1:" + std::to_string(service.At().port) + "\r\n") != std::string::npos);
    CHECK(asked.find("Origin:") == std::string::npos && asked.find("Cookie:") == std::string::npos);
}

void BelievesNobodyElse() {
    LoopbackHealth health(std::chrono::milliseconds(500));
    struct Case { const char* name; std::string answer; };
    for (const auto& [name, answer] : {Case{"another token", Http("401 Unauthorized", kHealthy)}, Case{"any server", Http("200 OK", "{\"status\":\"Healthy\"}")},
                                       Case{"a page", Http("200 OK", "<html>CapFrameX</html>")}, Case{"an ill one", Http("200 OK", "{\"status\":\"Unhealthy\",\"service\":\"CapFrameX.Service\"}")},
                                       Case{"without an end", Http("200 OK", kHealthy + std::string(100000, ' '))}, Case{"no HTTP", "hello\r\n\r\n"}, Case{"nothing", ""}}) {
        Server server(answer);
        CHECK_FOR(name, !health.Answers(server.At()));
    }

    // A redirect would take the token to where it points.
    Server target(Http("200 OK", kHealthy));
    Server redirect(Http("302 Found", "", "Location: http://127.0.0.1:" + std::to_string(target.At().port) + "/api/health\r\n"));
    CHECK(!health.Answers(redirect.At()) && target.Count() == 0);

    // Somebody who takes the connection and says nothing holds nobody up.
    Server slow(Http("200 OK", kHealthy), 3000);
    const auto begin = GetTickCount64();
    CHECK(!health.Answers(slow.At()));
    CHECK(GetTickCount64() - begin < 2000);

    std::uint16_t closed = 0;
    { Server gone(""); closed = gone.At().port; }
    CHECK(!health.Answers(Endpoint{closed, *Token::Parse(kToken)}));
}

void AsksItMore() {
    const std::string body = "{\"source\":{\"filePath\":\"C:\\\\a.json\"}}";
    Server service(Http("200 OK", body));
    CHECK(AskService(service.At(), "/api/app/paths") == body);
    const auto asked = service.Asked();
    // By 1.0 the answer comes in one piece.
    CHECK(asked.starts_with("GET /api/app/paths HTTP/1.0\r\n") && asked.find("\r\nX-CapFrameX-Token: " + kToken + "\r\n") != std::string::npos);

    Server large(Http("200 OK", std::string(500000, 'x')));
    CHECK(AskService(large.At(), "/")->size() == 500000);
    for (const auto& answer : {Http("404 Not Found", body), Http("401 Unauthorized", body), Http("200 OK", std::string(2000000, 'x')), std::string("HTTP/1.1 200 OK\r\n"), std::string()}) {
        Server other(answer);
        CHECK(!AskService(other.At(), "/"));
    }
    Server slow(Http("200 OK", body), 1000);
    CHECK(!AskService(slow.At(), "/", std::chrono::milliseconds(200)));
}

void Repairs() {
    CHECK(TaskSetUpBy(0) == TaskSetUp::Done && TaskSetUpBy(5) == TaskSetUp::Refused && TaskSetUpBy(1) == TaskSetUp::Failed && TaskSetUpBy(STILL_ACTIVE) == TaskSetUp::Failed);
    // Without the service's program there is nothing Windows could ask about.
    Installation none;
    none.service = std::filesystem::temp_directory_path() / "cx-no-such-folder";
    none.runtime = none.service / "run";
    CHECK(SetUpTask(none, nullptr) == TaskSetUp::Failed && !FindLog(none));

    const auto port = FindFreePort();
    CHECK(port && *port > 17337);
    if (port) {
        const SOCKET taken = socket(AF_INET, SOCK_STREAM, 0);
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_port = htons(*port);
        address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        CHECK(bind(taken, reinterpret_cast<sockaddr*>(&address), sizeof(address)) == 0);
        const auto next = FindFreePort();
        CHECK(next && *next > *port);
        closesocket(taken);
    }

    const auto folder = std::filesystem::temp_directory_path() / "cx-repairs-test";
    std::filesystem::remove_all(folder);
    std::filesystem::create_directories(folder / "run");
    std::filesystem::create_directories(folder / "Logs");
    HKEY variables = nullptr;
    // A registry of one file that nobody else sees.
    CHECK(RegLoadAppKeyW((folder / "variables").c_str(), &variables, KEY_ALL_ACCESS, 0, 0) == ERROR_SUCCESS);
    CHECK(ChoosePort(17339, variables));
    wchar_t text[16]{};
    DWORD size = sizeof(text);
    CHECK(RegGetValueW(variables, nullptr, L"CAPFRAMEX_SERVICE_PORT", RRF_RT_REG_SZ, nullptr, text, &size) == ERROR_SUCCESS && std::wstring(text) == L"17339");
    RegCloseKey(variables);

    Installation installation;
    installation.runtime = folder / "run";
    CHECK(!FindLog(installation));
    std::ofstream(folder / "Logs" / "CapFrameX.Service.log") << "x";
    CHECK(FindLog(installation) == folder / "Logs" / "CapFrameX.Service.log" && EndOfLog(installation) == "x");
    std::string lines;
    for (int i = 0; i < 1000; ++i) lines += "line " + std::to_string(i) + "\r\n";
    std::ofstream(folder / "Logs" / "CapFrameX.Service.log", std::ios::binary) << lines;
    const auto end = EndOfLog(installation);
    CHECK(end && end->starts_with("line ") && end->ends_with("line 999") && end->size() < 6000);
    std::ofstream(folder / "Logs" / "CapFrameX.Service.log", std::ios::binary) << "\r\n";
    CHECK(!EndOfLog(installation) && !EndOfLog(none));
    std::ofstream(folder / "Logs" / "CapFrameX.Service.log", std::ios::binary) << std::string(9000, 'x');
    CHECK(!EndOfLog(installation));

    // What the Explorer may be given, and nothing of it is.
    using cx::host::IsShowable;
    CHECK(IsShowable(folder, true) && !IsShowable(folder, false) && IsShowable(folder / "Logs" / "CapFrameX.Service.log", false) && !IsShowable(folder / "none", false));
    for (const wchar_t* bad : {L"", L"Logs", L"C:", L"C:Logs", L"\\\\?\\C:\\Windows", L"\\\\.\\C:\\Windows", L"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", L"shell:startup", L"https://www.capframex.com/", L"file:///C:/Windows"})
        CHECK(!IsShowable(bad, true) && !cx::host::ShowFolder(bad) && !cx::host::ShowFile(bad));
    std::filesystem::remove_all(folder);

    // The names and numbers are the service's.
    const std::string windows = "/../../../CapFrameX.Service.Windows/src/CapFrameX.Service.Windows.Platform/";
    CHECK(Source("Platform/ServiceExitCode.cs").find("AutostartRefused = 5;") != std::string::npos);
    CHECK(Source(windows + "ServiceLogFile.cs").find("FileName = \"CapFrameX.Service.log\"") != std::string::npos);
    CHECK(Source(windows + "Lifecycle/ServiceSwitches.cs").find("RegisterTaskSwitch = \"--register-task\"") != std::string::npos);
    const auto options = Source("/../CapFrameX.Service.Api/CapFrameXApiOptions.cs");
    CHECK(options.find("DefaultPort = 17337;") != std::string::npos && options.find("PortVariable = \"CAPFRAMEX_SERVICE_PORT\"") != std::string::npos);
}

void ReadsTheTaskScheduler() {
    // The clock's own task, which every Windows has. Its program is written with a variable, and so compared as text.
    const std::wstring clock = L"Microsoft\\Windows\\Time Synchronization\\SynchronizeTime";
    const auto ours = TaskStarter(L"%windir%\\system32\\sc.exe", clock).Look();
    CHECK(ours.launcher == Launcher::Ready || ours.launcher == Launcher::Running || ours.launcher == Launcher::Disabled);
    CHECK(TaskStarter(L"%WINDIR%\\System32\\SC.exe", clock).Look().launcher == ours.launcher);
    CHECK(TaskStarter(L"C:\\Program Files\\CapFrameX\\service\\CapFrameX.Service.Start.exe", clock).Look().launcher == Launcher::OfAnother);

    CHECK(TaskStarter(L"C:\\x.exe", L"CapFrameX no such task").Look().launcher == Launcher::Missing);
    CHECK(TaskStarter(L"C:\\x.exe", L"CapFrameX no such folder\\task").Look().launcher == Launcher::Missing);
    // One of another installation, or none, is not run either.
    CHECK(TaskStarter(L"C:\\x.exe", clock).Start().launcher == Launcher::OfAnother);
    CHECK(TaskStarter(L"C:\\x.exe", L"CapFrameX no such task").Start().launcher == Launcher::Missing);

    // Also on the thread of a window.
    std::thread([] {
        CHECK(SUCCEEDED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED)));
        CHECK(TaskStarter(L"C:\\x.exe", L"CapFrameX no such task").Look().launcher == Launcher::Missing);
        CoUninitialize();
    }).join();
}

void KnowsWhereTheServiceWrites() {
    const auto folder = std::filesystem::temp_directory_path() / "cx-installation-test";
    std::filesystem::remove_all(folder);
    std::filesystem::create_directories(folder / "service");

    const auto installed = Installation::Of(folder);
    wchar_t local[MAX_PATH]{};
    GetEnvironmentVariableW(L"LOCALAPPDATA", local, MAX_PATH);
    CHECK(installed && !installed->portable && installed->runtime == std::filesystem::path(local) / "CapFrameX" / "run");
    CHECK(installed && installed->starter == folder / "service" / "CapFrameX.Service.Start.exe");

    // Beside the service's program, as PortableMode of the service looks for it, and not beside the desktop program.
    std::ofstream(folder / "portable.json") << "{}";
    CHECK(!Installation::Of(folder)->portable);
    std::ofstream(folder / "service" / "portable.json") << "{}";
    const auto portable = Installation::Of(folder);
    CHECK(portable && portable->portable && portable->runtime == folder / "service" / "run");
    std::filesystem::remove_all(folder);
}

}  // namespace

int main() {
    WSADATA data;
    if (WSAStartup(MAKEWORD(2, 2), &data) != 0) return 1;
    AsksTheService();
    BelievesNobodyElse();
    AsksItMore();
    Repairs();
    ReadsTheTaskScheduler();
    KnowsWhereTheServiceWrites();
    WSACleanup();
    return failures ? 1 : 0;
}
