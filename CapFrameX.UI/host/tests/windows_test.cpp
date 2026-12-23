// The parts that talk to Windows: the request to a server the test plays, the Task Scheduler with what every Windows has, the folders
// of an installation. Nothing is registered, started or changed.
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
#include "windows/installation.h"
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
    ReadsTheTaskScheduler();
    KnowsWhereTheServiceWrites();
    WSACleanup();
    return failures ? 1 : 0;
}
