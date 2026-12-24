#include "loopback_health.h"

#include <algorithm>
#include <string>

#ifdef _WIN32
#include <winsock2.h>
#else
#include <arpa/inet.h>
#include <fcntl.h>
#include <netinet/in.h>
#include <sys/select.h>
#include <sys/socket.h>
#include <unistd.h>
#endif

namespace cx::service {
namespace {

using Steady = std::chrono::steady_clock;

#ifdef _WIN32
using Socket = SOCKET;
constexpr Socket kNone = INVALID_SOCKET;
constexpr int kSendFlags = 0;
struct Sockets {
    Sockets() { WSADATA data; ready = WSAStartup(MAKEWORD(2, 2), &data) == 0; }
    ~Sockets() { if (ready) WSACleanup(); }
    bool ready = false;
};
void CloseSocket(Socket socket) { closesocket(socket); }
bool DoNotBlock(Socket socket) { u_long on = 1; return ioctlsocket(socket, FIONBIO, &on) == 0; }
bool Busy() { return WSAGetLastError() == WSAEWOULDBLOCK; }
#else
using Socket = int;
constexpr Socket kNone = -1;
constexpr int kSendFlags = MSG_NOSIGNAL;
struct Sockets { bool ready = true; };
void CloseSocket(Socket socket) { close(socket); }
bool DoNotBlock(Socket socket) { return socket < FD_SETSIZE && fcntl(socket, F_SETFL, fcntl(socket, F_GETFL, 0) | O_NONBLOCK) == 0; }
bool Busy() { return errno == EINPROGRESS || errno == EAGAIN || errno == EWOULDBLOCK || errno == EINTR; }
#endif

// More than the answer has with its head.
constexpr std::size_t kLongest = 8192;

class Call {
public:
    explicit Call(Steady::time_point until) : until_(until), socket_(socket(AF_INET, SOCK_STREAM, 0)) {}
    ~Call() { if (socket_ != kNone) CloseSocket(socket_); }
    Call(const Call&) = delete;
    Call& operator=(const Call&) = delete;

    bool Open(std::uint16_t port) {
        if (socket_ == kNone || !DoNotBlock(socket_)) return false;
        sockaddr_in address{};
        address.sin_family = AF_INET;
        address.sin_port = htons(port);
        address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
        if (connect(socket_, reinterpret_cast<const sockaddr*>(&address), sizeof(address)) == 0) return true;
        return Busy() && Wait(true);
    }

    bool Send(const std::string& text) {
        for (std::size_t sent = 0; sent < text.size();) {
            const auto part = send(socket_, text.data() + sent, static_cast<int>(text.size() - sent), kSendFlags);
            if (part > 0) sent += static_cast<std::size_t>(part);
            else if (!Busy() || !Wait(true)) return false;
        }
        return true;
    }

    // Until the other side closes, as the request asks it to.
    bool Receive(std::string& text, std::size_t longest) {
        for (;;) {
            char part[2048];
            const auto read = recv(socket_, part, sizeof(part), 0);
            if (read == 0) return true;
            if (read > 0) text.append(part, static_cast<std::size_t>(read));
            else if (!Busy() || !Wait(false)) return false;
            if (text.size() > longest || Steady::now() >= until_) return false;
        }
    }

private:
    bool Wait(bool toWrite) {
        const auto left = std::chrono::duration_cast<std::chrono::microseconds>(until_ - Steady::now()).count();
        if (left <= 0) return false;
        fd_set wanted, failed;
        FD_ZERO(&wanted);
        FD_ZERO(&failed);
        FD_SET(socket_, &wanted);
        FD_SET(socket_, &failed);
        timeval time{};
        time.tv_sec = static_cast<decltype(time.tv_sec)>(left / 1000000);
        time.tv_usec = static_cast<decltype(time.tv_usec)>(left % 1000000);
        // Windows says of a connection that failed in the third set, Linux in the second.
        const int ready = select(static_cast<int>(socket_) + 1, toWrite ? nullptr : &wanted, toWrite ? &wanted : nullptr, &failed, &time);
        return ready > 0 && FD_ISSET(socket_, &wanted);
    }

    Steady::time_point until_;
    Socket socket_;
};

// Everything it says, its head included. By HTTP 1.0 it may not cut its answer into pieces.
std::optional<std::string> Get(const Endpoint& endpoint, const std::string& path, const char* version, std::chrono::milliseconds deadline, std::size_t longest) {
    const Sockets sockets;
    if (!sockets.ready) return std::nullopt;

    Call call(Steady::now() + deadline);
    std::string answer;
    if (!call.Open(endpoint.port) ||
        !call.Send("GET " + path + " HTTP/" + version + "\r\nHost: 127.0.0.1:" + std::to_string(endpoint.port) + "\r\nX-CapFrameX-Token: " + endpoint.token.Reveal() +
                         "\r\nAccept: application/json\r\nConnection: close\r\n\r\n") ||
        !call.Receive(answer, longest) || !answer.starts_with("HTTP/1.1 200 "))
        return std::nullopt;
    return answer;
}

}  // namespace

std::optional<std::string> AskService(const Endpoint& endpoint, const std::string& path, std::chrono::milliseconds deadline) {
    auto answer = Get(endpoint, path, "1.0", deadline, 1 << 20);
    const auto head = answer ? answer->find("\r\n\r\n") : std::string::npos;
    if (head == std::string::npos) return std::nullopt;
    return answer->substr(head + 4);
}

bool LoopbackHealth::Answers(const Endpoint& endpoint) {
    const auto found = Get(endpoint, "/api/health", "1.1", deadline_, kLongest);
    if (!found) return false;
    const auto& answer = *found;

    // Any server may say 200. The name is that of HealthController.
    return answer.find("\"CapFrameX.Service\"") != std::string::npos && answer.find("\"Healthy\"") != std::string::npos;
}

}  // namespace cx::service
