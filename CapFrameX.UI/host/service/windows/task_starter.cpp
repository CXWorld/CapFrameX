#include "task_starter.h"

#include <windows.h>
#include <comdef.h>
#include <oleauto.h>
#include <taskschd.h>
#include <wrl/client.h>

namespace cx::service {
namespace {

using Microsoft::WRL::ComPtr;

// Whatever the thread was before, it is that again afterwards. A window's thread is another apartment, which does as well.
class Com {
public:
    Com() : result_(CoInitializeEx(nullptr, COINIT_MULTITHREADED)) {}
    ~Com() { if (SUCCEEDED(result_)) CoUninitialize(); }
    Com(const Com&) = delete;
    Com& operator=(const Com&) = delete;
    HRESULT Result() const { return result_ == RPC_E_CHANGED_MODE ? S_OK : result_; }

private:
    HRESULT result_;
};

LauncherState Not(Launcher why, HRESULT error) {
    LauncherState state;
    state.launcher = why;
    state.error = static_cast<std::uint32_t>(error);
    return state;
}

LauncherState FromError(HRESULT error) {
    switch (static_cast<std::uint32_t>(error)) {
        case 0x80070002:  // no such task
        case 0x80070003: return Not(Launcher::Missing, S_OK);
        case 0x80041326: return Not(Launcher::Disabled, S_OK);
        case 0x80070005:  // access denied
        case 0x800710E0: return Not(Launcher::Refused, error);
        default: return Not(Launcher::Unavailable, error);
    }
}

// The program of the task's first action; nothing where it cannot be read, which says nothing against the task.
std::wstring ProgramOf(IRegisteredTask& task) {
    ComPtr<ITaskDefinition> definition;
    ComPtr<IActionCollection> actions;
    ComPtr<IAction> action;
    ComPtr<IExecAction> exec;
    _bstr_t path;
    if (FAILED(task.get_Definition(&definition)) || FAILED(definition->get_Actions(&actions)) || FAILED(actions->get_Item(1, &action)) ||
        FAILED(action.As(&exec)) || FAILED(exec->get_Path(path.GetAddress())) || path.length() == 0)
        return {};
    return std::wstring(path, path.length());
}

bool SameFile(const std::filesystem::path& a, const std::filesystem::path& b) {
    std::error_code error;
    if (std::filesystem::equivalent(a, b, error) && !error) return true;
    // Also where the file is gone: then the task is ours and the installation damaged.
    const auto x = a.lexically_normal().wstring(), y = b.lexically_normal().wstring();
    return CompareStringOrdinal(x.c_str(), static_cast<int>(x.size()), y.c_str(), static_cast<int>(y.size()), TRUE) == CSTR_EQUAL;
}

// Less than three seconds ago, in the local time the Task Scheduler answers in.
bool JustNow(DATE run) {
    SYSTEMTIME local;
    GetLocalTime(&local);
    DATE now = 0;
    if (!SystemTimeToVariantTime(&local, &now)) return false;
    const double seconds = (now - run) * 24 * 60 * 60;
    return seconds > -3 && seconds < 3;
}

}  // namespace

LauncherState TaskStarter::Ask(bool run) {
    const Com com;
    if (FAILED(com.Result())) return Not(Launcher::Unavailable, com.Result());

    ComPtr<ITaskService> service;
    HRESULT result = CoCreateInstance(CLSID_TaskScheduler, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&service));
    if (SUCCEEDED(result)) result = service->Connect(_variant_t(), _variant_t(), _variant_t(), _variant_t());
    ComPtr<ITaskFolder> folder;
    if (SUCCEEDED(result)) result = service->GetFolder(_bstr_t(L"\\"), &folder);
    if (FAILED(result)) return Not(Launcher::Unavailable, result);

    ComPtr<IRegisteredTask> task;
    result = folder->GetTask(_bstr_t(task_.c_str()), &task);
    if (FAILED(result)) return FromError(result);

    if (const auto program = ProgramOf(*task.Get()); !program.empty() && !SameFile(program, starter_)) return Not(Launcher::OfAnother, S_OK);

    VARIANT_BOOL enabled = VARIANT_TRUE;
    if (SUCCEEDED(task->get_Enabled(&enabled)) && enabled == VARIANT_FALSE) return Not(Launcher::Disabled, S_OK);

    if (run) {
        ComPtr<IRunningTask> running;
        result = task->Run(_variant_t(), &running);
        // One that runs already is as good.
        if (FAILED(result) && static_cast<std::uint32_t>(result) != 0x8004131F) return FromError(result);
    }

    TASK_STATE now = TASK_STATE_UNKNOWN;
    result = task->get_State(&now);
    if (FAILED(result)) return FromError(result);

    LauncherState state;
    state.launcher = now == TASK_STATE_RUNNING || now == TASK_STATE_QUEUED ? Launcher::Running : now == TASK_STATE_DISABLED ? Launcher::Disabled : Launcher::Ready;
    LONG last = 0;
    if (SUCCEEDED(task->get_LastTaskResult(&last))) state.lastResult = static_cast<std::uint32_t>(last);
    DATE began = 0;
    if (SUCCEEDED(task->get_LastRunTime(&began))) {
        static_assert(sizeof(began) == sizeof(state.lastRun));
        memcpy(&state.lastRun, &began, sizeof(began));
        state.ranJustNow = JustNow(began);
    }
    return state;
}

}  // namespace cx::service
