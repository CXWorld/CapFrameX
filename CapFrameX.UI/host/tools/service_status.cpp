// Says how the CapFrameX service stands, as the desktop program sees it. For looking into a PC; not shipped.
//
//   cx-service-status <service folder>            looks, and starts nothing
//   cx-service-status <service folder> --start    attaches, or starts the service by its task and waits
#include <chrono>
#include <cstdio>
#include <string_view>

#include "loopback_health.h"
#include "windows/installation.h"
#include "windows/task_starter.h"

using namespace cx::service;

namespace {

const char* NameOf(Launcher launcher) {
    switch (launcher) {
        case Launcher::Ready: return "ready";
        case Launcher::Running: return "running";
        case Launcher::Disabled: return "disabled";
        case Launcher::Missing: return "missing";
        case Launcher::OfAnother: return "of another installation";
        case Launcher::Refused: return "refused";
        case Launcher::Unavailable: return "the Task Scheduler does not answer";
    }
    return "?";
}

}  // namespace

int wmain(int count, wchar_t** arguments) {
    const bool start = count == 3 && std::wstring_view(arguments[2]) == L"--start";
    if (count != 2 && !start) {
        std::puts("cx-service-status <service folder> [--start]");
        return 2;
    }
    const auto installation = Installation::WithService(arguments[1]);
    if (!installation) {
        std::puts("Windows does not say where the user's files are.");
        return 1;
    }

    RuntimeFolder files(installation->runtime);
    TaskStarter starter(installation->starter);
    LoopbackHealth health;
    std::printf("runtime folder: %ls%s\n", installation->runtime.c_str(), installation->portable ? " (portable)" : "");

    if (!start) {
        const auto endpoint = files.Read();
        if (!endpoint) std::puts("service: has left no port and token");
        else std::printf("service: port %u, %s\n", static_cast<unsigned>(endpoint->port), health.Answers(*endpoint) ? "answers" : "does not answer");
        const auto state = starter.Look();
        std::printf("task: %s, last result 0x%X, error 0x%X\n", NameOf(state.launcher), state.lastResult, state.error);
        return 0;
    }

    SteadyClock clock;
    const auto begin = clock.Now();
    const auto seconds = [&] { return std::chrono::duration<double>(clock.Now() - begin).count(); };
    const auto connection = ServiceLink(files, starter, health, clock).Connect({}, [&](Progress progress, std::uint32_t percent) {
        if (progress == Progress::CopyingDatabase) std::printf("%5.2f s  copying the database, %u %%\n", seconds(), percent);
        else std::printf("%5.2f s  %s\n", seconds(), progress == Progress::Starting ? "starting" : progress == Progress::ChangingDatabase ? "changing the database" : "still starting");
    });
    if (connection.endpoint) {
        std::printf("%5.2f s  %s on port %u\n", seconds(), connection.started ? "started, answers" : "attached", static_cast<unsigned>(connection.endpoint->port));
        return 0;
    }
    const auto& failure = *connection.failure;
    const auto problem = cx::service::NameOf(failure.problem), repair = cx::service::NameOf(RepairFor(failure.problem));
    std::printf("%5.2f s  %.*s (0x%X), repair: %.*s\n", seconds(), static_cast<int>(problem.size()), problem.data(), failure.code, static_cast<int>(repair.size()), repair.data());
    return 1;
}
