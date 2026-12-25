#include "service_link.h"

#include <algorithm>

namespace cx::service {
namespace {

using namespace std::chrono_literals;

// The service's exit codes (ServiceExitCode; a test compares them) and those of its starter.
constexpr std::uint32_t kOk = 0;
constexpr std::uint32_t kNotElevated = 2;
constexpr std::uint32_t kPortInUse = 3;
constexpr std::uint32_t kAlreadyRunning = 4;
constexpr std::uint32_t kDatabaseUnusable = 6;
constexpr std::uint32_t kDatabaseNewer = 7;
constexpr std::uint32_t kDatabaseNotCopied = 8;
constexpr std::uint32_t kDatabaseNotChanged = 9;
constexpr std::uint32_t kDatabaseNewerWithCopy = 10;
constexpr std::uint32_t kStarterFoundNoService = 100;
constexpr std::uint32_t kStarterCouldNotStart = 101;
constexpr std::uint32_t kStarterNotElevated = 102;

// What the Task Scheduler says in the place of an exit code.
constexpr std::uint32_t kTaskIsRunning = 0x00041301;
constexpr std::uint32_t kTaskHasNotRun = 0x00041303;
constexpr std::uint32_t kTaskIsQueued = 0x00041325;
constexpr std::uint32_t kTaskWasEnded = 0x00041306;

enum class Verdict { NotOver, MayLive, Failed };

// What a run that is over says of the service.
Verdict Judge(std::uint32_t code, Problem& problem) {
    switch (code) {
        case kTaskIsRunning:
        case kTaskHasNotRun:
        case kTaskIsQueued:
            return Verdict::NotOver;
        // Another service of this user runs, or somebody ended the task: the service left its job and goes on. Both may still answer.
        case kAlreadyRunning:
        case kTaskWasEnded:
            return Verdict::MayLive;
        case kOk: problem = Problem::EndedAtOnce; break;
        case kNotElevated:
        case kStarterNotElevated: problem = Problem::NotElevated; break;
        case kPortInUse: problem = Problem::PortTaken; break;
        case kDatabaseUnusable: problem = Problem::DatabaseUnusable; break;
        case kDatabaseNewer: problem = Problem::DatabaseNewer; break;
        case kDatabaseNotCopied: problem = Problem::DatabaseNotCopied; break;
        case kDatabaseNotChanged: problem = Problem::DatabaseNotChanged; break;
        case kDatabaseNewerWithCopy: problem = Problem::DatabaseNewerCopied; break;
        case kStarterFoundNoService: problem = Problem::ServiceMissing; break;
        case kStarterCouldNotStart: problem = Problem::ServiceNotStartable; break;
        default: {
            // An error of Windows (0x8007....) or of the Task Scheduler (0x8004....) is one before the starter ran. What a program
            // that crashed ends with begins with 0xC or 0xE.
            const std::uint32_t facility = code >> 16;
            problem = facility == 0x8007 || facility == 0x8004 ? Problem::StarterNotRun : Problem::Crashed;
        }
    }
    return Verdict::Failed;
}

std::optional<Failure> Refusal(const LauncherState& state) {
    switch (state.launcher) {
        case Launcher::Missing: return Failure{Problem::TaskMissing, state.error};
        case Launcher::OfAnother: return Failure{Problem::TaskOfAnother, state.error};
        case Launcher::Disabled: return Failure{Problem::TaskDisabled, state.error};
        case Launcher::Refused: return Failure{Problem::TaskRefused, state.error};
        case Launcher::Unavailable: return Failure{Problem::SchedulerUnavailable, state.error};
        case Launcher::Ready:
        case Launcher::Running: break;
    }
    return std::nullopt;
}

}  // namespace

Repair RepairFor(Problem problem) {
    switch (problem) {
        case Problem::TaskMissing:
        case Problem::TaskOfAnother:
        case Problem::TaskDisabled:
        case Problem::TaskRefused:
        case Problem::NotElevated: return Repair::RegisterTask;
        case Problem::StarterNotRun:
        case Problem::ServiceMissing:
        case Problem::ServiceNotStartable:
        case Problem::DatabaseNewer: return Repair::RepairInstallation;
        case Problem::PortTaken: return Repair::ChooseAnotherPort;
        case Problem::DatabaseUnusable:
        case Problem::DatabaseNewerCopied:
        case Problem::DatabaseNotCopied:
        case Problem::DatabaseNotChanged:
        case Problem::Crashed:
        case Problem::NoAnswer: return Repair::ShowLog;
        case Problem::SchedulerUnavailable:
        case Problem::EndedAtOnce: return Repair::Retry;
    }
    return Repair::Retry;
}

std::string_view NameOf(Problem problem) {
    switch (problem) {
        case Problem::TaskMissing: return "taskMissing";
        case Problem::TaskOfAnother: return "taskOfAnother";
        case Problem::TaskDisabled: return "taskDisabled";
        case Problem::TaskRefused: return "taskRefused";
        case Problem::SchedulerUnavailable: return "schedulerUnavailable";
        case Problem::StarterNotRun: return "starterNotRun";
        case Problem::ServiceMissing: return "serviceMissing";
        case Problem::ServiceNotStartable: return "serviceNotStartable";
        case Problem::NotElevated: return "notElevated";
        case Problem::PortTaken: return "portTaken";
        case Problem::DatabaseUnusable: return "databaseUnusable";
        case Problem::DatabaseNewer: return "databaseNewer";
        case Problem::DatabaseNewerCopied: return "databaseNewerCopied";
        case Problem::DatabaseNotCopied: return "databaseNotCopied";
        case Problem::DatabaseNotChanged: return "databaseNotChanged";
        case Problem::EndedAtOnce: return "endedAtOnce";
        case Problem::Crashed: return "crashed";
        case Problem::NoAnswer: return "noAnswer";
    }
    return "noAnswer";
}

std::string_view NameOf(Repair repair) {
    switch (repair) {
        case Repair::Retry: return "retry";
        case Repair::RegisterTask: return "registerTask";
        case Repair::RepairInstallation: return "repairInstallation";
        case Repair::ChooseAnotherPort: return "chooseAnotherPort";
        case Repair::ShowLog: return "showLog";
    }
    return "retry";
}

Clock::Time SteadyClock::Now() { return std::chrono::steady_clock::now(); }

void SteadyClock::Sleep(std::chrono::milliseconds time) {
    std::unique_lock lock(gate_);
    wake_.wait_for(lock, time, [this] { return stopped_; });
}

void SteadyClock::Stop() {
    {
        const std::scoped_lock lock(gate_);
        stopped_ = true;
    }
    wake_.notify_all();
}

bool SteadyClock::Stopped() {
    const std::scoped_lock lock(gate_);
    return stopped_;
}

std::optional<Endpoint> ServiceLink::Answering() {
    auto endpoint = files_.Read();
    if (endpoint && health_.Answers(*endpoint)) return endpoint;
    return std::nullopt;
}

std::optional<Endpoint> ServiceLink::AnotherThan(const std::optional<Endpoint>& known) {
    auto endpoint = files_.Read();
    if (!endpoint || (known && known->port == endpoint->port && known->token.Reveal() == endpoint->token.Reveal())) return std::nullopt;
    // The files are there before it answers, and stay behind when it is killed.
    return health_.Answers(*endpoint) ? endpoint : std::nullopt;
}

Connection ServiceLink::Connect(const Budget& budget, const Tell& tell) {
    Connection connection;

    // The service first, whatever the task says: it may have been started without it, or go on after somebody ended the task.
    if ((connection.endpoint = Answering())) return connection;

    auto state = starter_.Look();
    if ((connection.failure = Refusal(state))) return connection;

    if (tell) tell(Progress::Starting, 0);
    const auto begin = clock_.Now();
    // What it said last that it is at, and when that was news. What is there now may be left from one that was killed.
    auto work = files_.Working();
    auto news = begin;
    bool atWork = false, gone = false;
    const auto before = state;

    // Where it runs already, at the logon or for another window, there is nothing to start and only to wait for.
    if (state.launcher == Launcher::Ready) {
        if ((connection.failure = Refusal(starter_.Start()))) return connection;
        connection.started = true;
    }

    auto pause = 50ms;
    bool toldLonger = false;
    // Whether the run this waits for has begun: before that the last result is that of the run before.
    bool begun = state.launcher == Launcher::Running;
    // A result counts when it was read twice: between two of its own entries the Task Scheduler may be asked as well.
    std::optional<std::uint32_t> readOnce;

    while (!clock_.Stopped() && clock_.Now() - news < budget.limit) {
        clock_.Sleep(pause);
        pause = std::min(pause * 3 / 2, std::chrono::milliseconds(400));

        const auto now = files_.Working();
        // While the service writes it, it is empty for a moment.
        const bool perhapsGone = !now && work && !gone;
        gone = !now;
        if (now != work && !perhapsGone) {
            work = now;
            const bool works = work && work->step != Step::Needs;
            if (works || atWork) {
                news = clock_.Now();
                // Done with it, and still to come up.
                if (tell) tell(!works ? Progress::StillStarting : work->step == Step::Copying ? Progress::CopyingDatabase : Progress::ChangingDatabase, works ? work->number : 0);
                toldLonger = true;
            }
            atWork = works;
            // It is at that and answers nobody, and Windows takes two seconds to say so.
            if (works) continue;
        }

        if ((connection.endpoint = Answering())) return connection;

        state = starter_.Look();
        begun = begun || state.launcher == Launcher::Running || state.lastRun != before.lastRun || (before.ranJustNow && clock_.Now() - begin > 2s);

        if (begun && state.launcher == Launcher::Ready) {
            Problem problem{};
            if (Judge(state.lastResult, problem) == Verdict::Failed) {
                if (readOnce == state.lastResult) {
                    connection.failure = Failure{problem, state.lastResult};
                    const auto left = files_.Working();
                    if (problem == Problem::DatabaseNotCopied && left && left->step == Step::Needs) connection.failure->needs = left->number;
                    return connection;
                }
                readOnce = state.lastResult;
            }
        } else {
            readOnce.reset();
        }

        if (!toldLonger && clock_.Now() - begin >= budget.patience) {
            toldLonger = true;
            if (tell) tell(Progress::StillStarting, 0);
        }
    }

    connection.failure = Failure{Problem::NoAnswer, state.launcher == Launcher::Ready ? state.lastResult : 0};
    return connection;
}

}  // namespace cx::service
