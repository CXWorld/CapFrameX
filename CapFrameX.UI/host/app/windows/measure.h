#pragma once

// Only in a build for measuring (CX_HOST_MEASURE): parameters that let a script use a service of its own and look at the page. A build
// for users has none of this, and none of Chromium's switches either.
#ifdef CX_HOST_MEASURE

#include <windows.h>

#include <filesystem>
#include <string>
#include <string_view>
#include <vector>

#include "../host.h"
#include "service_link.h"

namespace cx::host {

struct Measure {
    std::filesystem::path serviceFolder;  // --cx-service=<folder>
    std::filesystem::path own;            // --cx-own=<folder>: logs and the browser's files
    bool direct = false;                  // --cx-direct: the starter is run by this program instead of by the task
    bool deaf = false;                    // --cx-deaf: does not answer a second start, as a program that ends
    bool stubborn = false;                // --cx-stubborn: ends no dialog, as if Windows asked something nobody thought of
    Outcome repair = Outcome::Done;       // --cx-repair=cancelled|refused|failed: what comes of a repair, which this build only writes down

    explicit Measure(const std::vector<std::wstring>& arguments) {
        for (const std::wstring_view argument : arguments) {
            if (argument.starts_with(L"--cx-service=")) serviceFolder = argument.substr(13);
            if (argument.starts_with(L"--cx-own=")) own = argument.substr(9);
            if (argument == L"--cx-direct") direct = true;
            if (argument == L"--cx-deaf") deaf = true;
            if (argument == L"--cx-stubborn") stubborn = true;
            if (argument == L"--cx-repair=cancelled") repair = Outcome::Cancelled;
            if (argument == L"--cx-repair=refused") repair = Outcome::Refused;
            if (argument == L"--cx-repair=failed") repair = Outcome::Failed;
        }
    }
};

// The starter as the task would run it.
class DirectStarter final : public service::ServiceStarter {
public:
    explicit DirectStarter(std::filesystem::path starter) : starter_(std::move(starter)) {}
    ~DirectStarter() override { if (process_) CloseHandle(process_); }
    DirectStarter(const DirectStarter&) = delete;
    DirectStarter& operator=(const DirectStarter&) = delete;

    service::LauncherState Look() override {
        if (!process_) return {service::Launcher::Ready, 0x41303, 0};
        if (WaitForSingleObject(process_, 0) == WAIT_TIMEOUT) return {service::Launcher::Running, 0x41301, 1};
        DWORD code = 0;
        GetExitCodeProcess(process_, &code);
        return {service::Launcher::Ready, code, 1};
    }
    service::LauncherState Start() override {
        STARTUPINFOW startup{};
        startup.cb = sizeof(startup);
        PROCESS_INFORMATION process{};
        std::wstring line = L"\"" + starter_.wstring() + L"\"";
        if (!CreateProcessW(starter_.c_str(), line.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &startup, &process)) return {service::Launcher::Missing, 0, 0, false, GetLastError()};
        CloseHandle(process.hThread);
        process_ = process.hProcess;
        return {service::Launcher::Running};
    }

private:
    std::filesystem::path starter_;
    HANDLE process_ = nullptr;
};

}  // namespace cx::host

#endif
