#pragma once

#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <functional>
#include <mutex>
#include <optional>
#include <string_view>

#include "endpoint.h"

// Finding the CapFrameX service, starting it where it does not run, and saying in one word why that failed (Windows service plan
// 2.3, UI plan 6.2). Nothing in here knows the shell, a window or an operating system.
namespace cx::service {

// Why there is no service to talk to. Each has one repair action (RepairFor).
enum class Problem {
    TaskMissing,          // nothing is set up that could start it
    TaskOfAnother,        // what is set up starts another installation
    TaskDisabled,         // somebody switched it off
    TaskRefused,          // Windows does not let this user run it
    SchedulerUnavailable, // the Task Scheduler itself does not answer
    StarterNotRun,        // the Task Scheduler could not run the starter
    ServiceMissing,       // the starter found no service beside it
    ServiceNotStartable,  // Windows could not start the service's file
    NotElevated,          // it ran without the administrator rights it needs
    PortTaken,            // something else listens where it wants to
    DatabaseUnusable,     // its database is damaged or cannot be opened, and it does not begin with another one by itself
    DatabaseNewer,        // its database is a later version's
    DatabaseNewerCopied,  // the same, and beside it lies a copy this version can use
    DatabaseNotCopied,    // an update changes the database, and it could not make the copy it makes before
    DatabaseNotChanged,   // an update could not change the database; there is the copy from before
    EndedAtOnce,          // it ended in order right after its start
    Crashed,              // it ended with an error nobody handled
    NoAnswer,             // it runs, or should, and does not answer
};

// What the user is offered.
enum class Repair {
    Retry,               // start it once more
    RegisterTask,        // set the task up anew, which asks for administrator rights
    RepairInstallation,  // files are missing or damaged
    ChooseAnotherPort,
    ShowLog,             // the end of the service's log says more
};

Repair RepairFor(Problem problem);

// Names for the page. They do not change: its texts hang on them.
std::string_view NameOf(Problem problem);
std::string_view NameOf(Repair repair);

struct Failure {
    Problem problem;
    // The task's last result, or the error of Windows behind it; 0 where there is none.
    std::uint32_t code = 0;
    // How much room the copy of the database needs, in MB; 0 where that is not what is wrong.
    std::uint32_t needs = 0;
};

// What starts the service: on Windows its scheduled task.
enum class Launcher { Ready, Running, Disabled, Missing, OfAnother, Refused, Unavailable };

struct LauncherState {
    Launcher launcher = Launcher::Missing;
    // What the last run ended with, when it began, as a value that only says "the same" or "another one", and whether that was within
    // the last seconds: the Task Scheduler counts in seconds, and two runs may have the same value.
    std::uint32_t lastResult = 0;
    std::uint64_t lastRun = 0;
    bool ranJustNow = false;
    // The error of Windows, where the launcher could not be asked.
    std::uint32_t error = 0;
};

class ServiceStarter {
public:
    virtual ~ServiceStarter() = default;
    virtual LauncherState Look() = 0;
    // Starts it and does not wait. Ready or Running where that worked, else why not.
    virtual LauncherState Start() = 0;
};

class HealthProbe {
public:
    virtual ~HealthProbe() = default;
    // Whether the CapFrameX service answers there and takes the token.
    virtual bool Answers(const Endpoint& endpoint) = 0;
};

class Clock {
public:
    using Time = std::chrono::steady_clock::time_point;
    virtual ~Clock() = default;
    virtual Time Now() = 0;
    virtual void Sleep(std::chrono::milliseconds time) = 0;
    // Nobody waits any more.
    virtual bool Stopped() { return false; }
};

// The real one. Whoever waits by it can be called off from another thread: Stop ends a Sleep, and there is none after it.
class SteadyClock final : public Clock {
public:
    Time Now() override;
    void Sleep(std::chrono::milliseconds time) override;
    void Stop();
    bool Stopped() override;

private:
    std::mutex gate_;
    std::condition_variable wake_;
    bool stopped_ = false;
};

// How long to wait. After `patience` whoever asked is told that it takes longer; after `limit` it is a failure, though the service
// may still come up. The first start after an update copies the database and changes it, which takes as long as that is large: while
// the service says that it goes on, nobody gives up.
struct Budget {
    std::chrono::milliseconds patience{5000};
    std::chrono::milliseconds limit{30000};
};

enum class Progress { Starting, StillStarting, CopyingDatabase, ChangingDatabase };

// Hears how it goes, with CopyingDatabase how much of it is done, in percent.
using Tell = std::function<void(Progress, std::uint32_t)>;

struct Connection {
    std::optional<Endpoint> endpoint;
    std::optional<Failure> failure;
    // Whether this call started it.
    bool started = false;
};

class ServiceLink {
public:
    ServiceLink(ServiceFiles& files, ServiceStarter& starter, HealthProbe& health, Clock& clock)
        : files_(files), starter_(starter), health_(health), clock_(clock) {}

    // Attaches to the service that runs; starts one where none does, and waits for it. Blocks: not for the thread of a window.
    Connection Connect(const Budget& budget = {}, const Tell& tell = {});

    // The service that answers now, where it is another than the known one: it was started again, with a new token, or only after nobody waited for it
    // any more. Starts nothing.
    std::optional<Endpoint> AnotherThan(const std::optional<Endpoint>& known);

private:
    std::optional<Endpoint> Answering();

    ServiceFiles& files_;
    ServiceStarter& starter_;
    HealthProbe& health_;
    Clock& clock_;
};

}  // namespace cx::service
