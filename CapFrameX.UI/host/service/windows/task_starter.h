#pragma once

#include <filesystem>
#include <string>

#include "../service_link.h"

namespace cx::service {

// The scheduled task "CapFrameX Service", which starts the service with administrator rights and without asking (Windows service
// plan 2.2). Asked through Task Scheduler 2.0, for which nobody needs rights of his own.
class TaskStarter final : public ServiceStarter {
public:
    // The starter this installation's task has to run. A task that runs another one belongs to another installation, and would
    // start a service whose port and token are somewhere else.
    explicit TaskStarter(std::filesystem::path starter, std::wstring task = L"CapFrameX Service")
        : starter_(std::move(starter)), task_(std::move(task)) {}

    LauncherState Look() override { return Ask(false); }
    LauncherState Start() override { return Ask(true); }

private:
    LauncherState Ask(bool run);

    std::filesystem::path starter_;
    std::wstring task_;
};

}  // namespace cx::service
