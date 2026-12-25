// Finding and starting the service, against a PC whose time, task and service the test plays.
#include <algorithm>
#include <functional>
#include <map>
#include <regex>
#include <set>
#include <string>
#include <thread>
#include <vector>

#include "check.h"
#include "service_link.h"
#include "source.h"

using namespace cx::service;
using namespace std::chrono_literals;
using Ms = std::chrono::milliseconds;

namespace {

constexpr Ms kNever{1000000000};

struct Pc final : ServiceFiles, ServiceStarter, HealthProbe, Clock {
    // What the PC does. Times are those since the start of the task, or of the test where nobody starts it.
    Ms filesAt = 0ms, answersAt = kNever;
    Launcher look = Launcher::Ready, start = Launcher::Ready;
    Ms runsFrom = 0ms, runsTo = kNever;      // when the task's run begins and when it is over
    std::uint32_t before = 0x41303, endsWith = 0;
    std::uint64_t runBefore = 7, runAfter = 8;
    bool ranJustNow = false;
    std::map<int, LauncherState> odd;         // what a certain look says instead
    std::function<std::optional<Work>(Ms)> says;  // what the service says that it is at

    // What was done to it.
    Ms now = 0ms;
    std::optional<Ms> startedAt;
    int looks = 0, starts = 0;
    std::vector<std::pair<Ms, Progress>> told;
    std::vector<std::uint32_t> numbers;

    Ms Since() const { return now - startedAt.value_or(0ms); }
    std::optional<Endpoint> Read() override {
        if (Since() < filesAt) return std::nullopt;
        return Endpoint{static_cast<std::uint16_t>(Since() >= answersAt ? 17400 : 17399), *Token::Parse("AbCdEfGhIjKlMnOpQrStUvWxYz")};
    }
    std::optional<Work> Working() override { return says ? says(now) : std::nullopt; }
    bool Answers(const Endpoint& endpoint) override { return endpoint.port == 17400; }
    LauncherState Look() override {
        const auto at = odd.find(looks++);
        if (at != odd.end()) return at->second;
        LauncherState state{look, before, runBefore, ranJustNow};
        if (look != Launcher::Ready || (!startedAt && runsFrom == 0ms)) return state;
        if (Since() >= runsFrom) state = {Since() < runsTo ? Launcher::Running : Launcher::Ready, Since() < runsTo ? 0x41301 : endsWith, runAfter};
        return state;
    }
    LauncherState Start() override {
        starts++;
        if (start == Launcher::Ready) startedAt = now;
        return {start, 0, 0, false, start == Launcher::Ready ? 0u : 0x80070005u};
    }
    Time Now() override { return Time(now); }
    void Sleep(Ms time) override { now += time; }

    Connection Connect() {
        return ServiceLink(*this, *this, *this, *this).Connect({}, [this](Progress progress, std::uint32_t number) { told.emplace_back(now, progress); numbers.push_back(number); });
    }
};

void Attaches() {
    Pc pc;
    pc.answersAt = 0ms;
    pc.look = Launcher::Missing;
    const auto connection = pc.Connect();
    CHECK(connection.endpoint && connection.endpoint->port == 17400 && !connection.failure && !connection.started);
    // Whatever the task says: it is not even asked.
    CHECK(pc.looks == 0 && pc.starts == 0 && pc.told.empty() && pc.now == 0ms);
}

void SeesThatItWasStartedAgain() {
    struct Files final : ServiceFiles {
        std::optional<Endpoint> there;
        std::optional<Endpoint> Read() override { return there; }
    } files;
    struct Health final : HealthProbe {
        bool answers = true;
        int asked = 0;
        bool Answers(const Endpoint&) override { asked++; return answers; }
    } health;
    Pc pc;
    ServiceLink link(files, pc, health, pc);
    const Endpoint first{17400, *Token::Parse("AbCdEfGhIjKlMnOpQrStUvWxYz")}, newToken{17400, *Token::Parse("ZbCdEfGhIjKlMnOpQrStUvWxYz")}, newPort{17401, first.token};

    CHECK(!link.AnotherThan(first) && !link.AnotherThan(std::nullopt));
    files.there = first;
    // The known one is not asked every two seconds.
    CHECK(!link.AnotherThan(first) && health.asked == 0);
    // Nobody was known: it was started after the window had given up.
    CHECK(link.AnotherThan(std::nullopt));
    for (const auto& other : {newToken, newPort}) {
        files.there = other;
        const auto found = link.AnotherThan(first);
        CHECK(found && found->port == other.port && found->token.Reveal() == other.token.Reveal());
    }
    health.answers = false;
    CHECK(!link.AnotherThan(first) && !link.AnotherThan(std::nullopt));
    CHECK(pc.looks == 0 && pc.starts == 0);
}

void IsCalledOff() {
    // Whoever closes the window does not wait half a minute for a service that does not come.
    SteadyClock clock;
    Pc pc;
    const auto begin = std::chrono::steady_clock::now();
    std::thread closes([&] { std::this_thread::sleep_for(100ms); clock.Stop(); });
    const auto connection = ServiceLink(pc, pc, pc, clock).Connect();
    closes.join();
    const auto took = std::chrono::steady_clock::now() - begin;
    CHECK(!connection.endpoint && took >= 90ms && took < 5s && clock.Stopped());
    // Also one that only begins then.
    CHECK(!ServiceLink(pc, pc, pc, clock).Connect().endpoint);
    clock.Sleep(60s);
    CHECK(std::chrono::steady_clock::now() - begin < 10s);

    // And out of the middle of a long pause.
    SteadyClock other;
    const auto since = std::chrono::steady_clock::now();
    std::thread wakes([&] { std::this_thread::sleep_for(100ms); other.Stop(); });
    other.Sleep(8s);
    wakes.join();
    CHECK(std::chrono::steady_clock::now() - since < 5s);
}

void Starts() {
    Pc pc;
    pc.filesAt = 1800ms;
    pc.answersAt = 1900ms;
    const auto connection = pc.Connect();
    CHECK(connection.endpoint && connection.started && !connection.failure && pc.starts == 1);
    CHECK(pc.now >= 1900ms && pc.now < 2400ms);
    CHECK(pc.told.size() == 1 && pc.told[0].second == Progress::Starting);
}

void SaysThatItTakesLonger() {
    Pc pc;
    pc.answersAt = 9000ms;
    CHECK(pc.Connect().endpoint);
    CHECK(pc.told.size() == 2 && pc.told[1].second == Progress::StillStarting && pc.told[1].first >= 5000ms && pc.told[1].first < 5500ms);
}

void GivesUp() {
    Pc pc;
    const auto connection = pc.Connect();
    CHECK(!connection.endpoint && connection.failure && connection.failure->problem == Problem::NoAnswer && connection.failure->code == 0);
    CHECK(pc.now >= 30000ms && pc.now < 31000ms && pc.starts == 1);
}

void WaitsWhileTheDatabaseIsCopiedAndChanged() {
    // A large one: two minutes for the copy, one more for the change, and a moment until it answers.
    Pc pc;
    pc.answersAt = 190000ms;
    pc.says = [](Ms now) -> std::optional<Work> {
        if (now < 1000ms || now > 180000ms) return std::nullopt;
        // Written anew, it is empty for a moment.
        if (now % 7000ms < 200ms) return std::nullopt;
        return now < 120000ms ? Work{Step::Copying, static_cast<std::uint32_t>(now / 1200ms)} : Work{Step::Changing, static_cast<std::uint32_t>(now.count())};
    };
    const auto connection = pc.Connect();
    CHECK(connection.endpoint && !connection.failure && pc.now >= 190000ms && pc.now < 191000ms);
    CHECK(pc.told[1].second == Progress::CopyingDatabase && pc.told[1].first < 2000ms && pc.numbers[1] < 2);
    CHECK(pc.told.back().second == Progress::StillStarting && pc.told.back().first > 180000ms);
    int copying = 0, changing = 0, slow = 0;
    for (std::size_t i = 1; i < pc.told.size(); i++) {
        copying += pc.told[i].second == Progress::CopyingDatabase;
        changing += pc.told[i].second == Progress::ChangingDatabase;
        slow += pc.told[i].second == Progress::StillStarting;
        CHECK(pc.told[i].second != Progress::CopyingDatabase || pc.numbers[i] >= pc.numbers[i - 1]);
    }
    CHECK(copying > 90 && changing > 90 && slow == 1);
}

void OneThatHangsInTheMiddleIsGivenUp() {
    Pc pc;
    pc.says = [](Ms now) -> std::optional<Work> { return now < 1000ms ? std::nullopt : std::optional(Work{Step::Copying, static_cast<std::uint32_t>(std::min(now, 40000ms) / 1000ms)}); };
    const auto connection = pc.Connect();
    CHECK(connection.failure && connection.failure->problem == Problem::NoAnswer && pc.now >= 69000ms && pc.now < 72000ms);
}

void WhatAKilledServiceSaidIsNoNews() {
    // It is there from the beginning, and goes with the next service.
    for (const Ms goes : {kNever, 2000ms}) {
        Pc pc;
        pc.says = [goes](Ms now) -> std::optional<Work> { return now < goes ? std::optional(Work{Step::Copying, 40}) : std::nullopt; };
        const auto connection = pc.Connect();
        CHECK(connection.failure && connection.failure->problem == Problem::NoAnswer && pc.now < 31000ms);
        CHECK(pc.told.size() == 2 && pc.told[1].second == Progress::StillStarting && pc.told[1].first >= 5000ms);
    }
}

void SaysHowMuchRoomTheCopyNeeds() {
    for (const std::uint32_t code : {8u, 9u}) {
        Pc pc;
        pc.runsTo = 1500ms;
        pc.endsWith = code;
        pc.says = [](Ms now) -> std::optional<Work> { return now < 1200ms ? std::nullopt : std::optional(Work{Step::Needs, 1234}); };
        const auto connection = pc.Connect();
        CHECK(connection.failure && connection.failure->code == code && connection.failure->needs == (code == 8 ? 1234u : 0u));
        CHECK(pc.told.size() == 1);
    }
}

void NamesWhyItCannotStart() {
    const std::map<Launcher, Problem> expected{{Launcher::Missing, Problem::TaskMissing}, {Launcher::OfAnother, Problem::TaskOfAnother}, {Launcher::Disabled, Problem::TaskDisabled},
                                               {Launcher::Refused, Problem::TaskRefused}, {Launcher::Unavailable, Problem::SchedulerUnavailable}};
    for (const auto& [launcher, problem] : expected) {
        const auto name = std::string(NameOf(problem));
        Pc looked;
        looked.look = launcher;
        auto connection = looked.Connect();
        CHECK_FOR(name.c_str(), connection.failure && connection.failure->problem == problem && looked.starts == 0 && looked.now == 0ms && looked.told.empty());

        // Also where only the start says so: between the two somebody may change it.
        Pc started;
        started.start = launcher;
        connection = started.Connect();
        CHECK_FOR(name.c_str(), connection.failure && connection.failure->problem == problem && connection.failure->code == 0x80070005 && !connection.started);
    }
}

void NamesWhatItEndedWith() {
    const std::map<std::uint32_t, Problem> expected{
        {0, Problem::EndedAtOnce}, {1, Problem::Crashed}, {2, Problem::NotElevated}, {3, Problem::PortTaken}, {5, Problem::Crashed}, {6, Problem::DatabaseUnusable}, {7, Problem::DatabaseNewer}, {8, Problem::DatabaseNotCopied}, {9, Problem::DatabaseNotChanged}, {10, Problem::DatabaseNewerCopied},
        {100, Problem::ServiceMissing}, {101, Problem::ServiceNotStartable}, {102, Problem::NotElevated},
        {0xE0434352, Problem::Crashed}, {0xC0000005, Problem::Crashed}, {0x80070002, Problem::StarterNotRun}, {0x80041301, Problem::StarterNotRun}};
    for (const auto& [code, problem] : expected) {
        const auto name = std::to_string(code);
        Pc pc;
        pc.runsTo = 600ms;
        pc.endsWith = code;
        const auto connection = pc.Connect();
        CHECK_FOR(name.c_str(), connection.failure && connection.failure->problem == problem && connection.failure->code == code && connection.started);
        // It does not wait for what cannot come any more.
        CHECK_FOR(name.c_str(), pc.now < 2000ms);
    }
}

void DoesNotTakeTheRunBeforeForItsOwn() {
    // The port was taken yesterday. The Task Scheduler takes its time today, and then all is well.
    Pc pc;
    pc.before = 3;
    pc.runsFrom = 4000ms;
    pc.answersAt = 6000ms;
    CHECK(pc.Connect().endpoint);

    // It never begins: that is no answer, and not yesterday's reason.
    Pc never;
    never.before = 3;
    never.runsFrom = kNever;
    const auto connection = never.Connect();
    CHECK(connection.failure && connection.failure->problem == Problem::NoAnswer);
}

void TwoRunsInOneSecond() {
    // "Try again" right after a failure: the Task Scheduler gives both runs the same time.
    Pc pc;
    pc.before = 3;
    pc.ranJustNow = true;
    pc.runAfter = pc.runBefore;
    pc.runsTo = 10ms;
    pc.endsWith = 3;
    const auto connection = pc.Connect();
    CHECK(connection.failure && connection.failure->problem == Problem::PortTaken && pc.now < 3500ms);
}

void OneThatMayGoOnIsWaitedFor() {
    // 4: another service of this user runs. 0x41306: somebody ended the task, which the service survives.
    for (const std::uint32_t code : {0x4u, 0x41306u}) {
        const auto name = std::to_string(code);
        Pc pc;
        pc.runsTo = 300ms;
        pc.endsWith = code;
        pc.answersAt = 4000ms;
        CHECK_FOR(name.c_str(), pc.Connect().endpoint);

        Pc silent;
        silent.runsTo = 300ms;
        silent.endsWith = code;
        const auto connection = silent.Connect();
        CHECK_FOR(name.c_str(), connection.failure && connection.failure->problem == Problem::NoAnswer && connection.failure->code == code);
    }
}

void OneThatStartsAlreadyIsNotStartedAgain() {
    Pc pc;
    pc.look = Launcher::Running;
    pc.answersAt = 1500ms;
    const auto connection = pc.Connect();
    CHECK(connection.endpoint && !connection.started && pc.starts == 0);
}

void ALookBetweenTwoEntriesDecidesNothing() {
    Pc pc;
    pc.answersAt = 1500ms;
    pc.odd[2] = {Launcher::Ready, 3, 8};
    CHECK(pc.Connect().endpoint);
}

void NamesAreFixedAndEachHasARepair() {
    std::set<std::string_view> names;
    for (int i = 0; i <= static_cast<int>(Problem::NoAnswer); i++) {
        const auto problem = static_cast<Problem>(i);
        names.insert(NameOf(problem));
        CHECK(!NameOf(RepairFor(problem)).empty());
    }
    CHECK(names.size() == static_cast<std::size_t>(Problem::NoAnswer) + 1);
    CHECK(RepairFor(Problem::TaskMissing) == Repair::RegisterTask && RepairFor(Problem::PortTaken) == Repair::ChooseAnotherPort);
    CHECK(RepairFor(Problem::ServiceMissing) == Repair::RepairInstallation && RepairFor(Problem::Crashed) == Repair::ShowLog);
}

// The numbers are those of ServiceExitCode, and it has none this side does not know.
void KnowsTheServicesExitCodes() {
    const std::map<std::string, std::uint32_t> known{{"Ok", 0}, {"Failed", 1}, {"NotElevated", 2}, {"PortInUse", 3}, {"AlreadyRunning", 4}, {"AutostartRefused", 5}, {"DatabaseUnusable", 6}, {"DatabaseNewer", 7}, {"DatabaseNotCopied", 8}, {"DatabaseNotChanged", 9}, {"DatabaseNewerWithCopy", 10},
                                                     {"StarterFoundNoService", 100}, {"StarterCouldNotStart", 101}, {"StarterNotElevated", 102}};
    const auto source = Source("Platform/ServiceExitCode.cs");
    std::map<std::string, std::uint32_t> found;
    const std::regex constant("public const int (\\w+) = (\\d+);");
    for (std::sregex_iterator at(source.begin(), source.end(), constant), end; at != end; ++at) found[(*at)[1]] = static_cast<std::uint32_t>(std::stoul((*at)[2]));
    CHECK(found == known);
}

}  // namespace

int main() {
    Attaches();
    SeesThatItWasStartedAgain();
    IsCalledOff();
    Starts();
    SaysThatItTakesLonger();
    GivesUp();
    WaitsWhileTheDatabaseIsCopiedAndChanged();
    OneThatHangsInTheMiddleIsGivenUp();
    WhatAKilledServiceSaidIsNoNews();
    SaysHowMuchRoomTheCopyNeeds();
    NamesWhyItCannotStart();
    NamesWhatItEndedWith();
    DoesNotTakeTheRunBeforeForItsOwn();
    TwoRunsInOneSecond();
    OneThatMayGoOnIsWaitedFor();
    OneThatStartsAlreadyIsNotStartedAgain();
    ALookBetweenTwoEntriesDecidesNothing();
    NamesAreFixedAndEachHasARepair();
    KnowsTheServicesExitCodes();
    return failures ? 1 : 0;
}
