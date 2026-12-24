#include "file_manager.h"

#include <objbase.h>
#include <shellapi.h>
#include <shlobj_core.h>
#include <shobjidl_core.h>
#include <wrl/client.h>

#include <atomic>
#include <memory>

namespace cx::host {
namespace {

struct Free {
    using pointer = PIDLIST_ABSOLUTE;
    void operator()(pointer item) const { ILFree(item); }
};
using Item = std::unique_ptr<ITEMIDLIST, Free>;

class Com {
public:
    Com() : result_(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE)) {}
    ~Com() { if (SUCCEEDED(result_)) CoUninitialize(); }
    Com(const Com&) = delete;
    Com& operator=(const Com&) = delete;

private:
    HRESULT result_;
};

using Microsoft::WRL::ComPtr;

// The thread that has the dialog open.
std::atomic<DWORD> choosing = 0;

}  // namespace

bool IsShowable(const std::filesystem::path& path, bool folder) {
    const auto& text = path.native();
    // C:\... or \\server\share\..., and not the names for devices behind \\?\ and \\.\.
    if (!path.is_absolute() || text.find(L'\0') != std::wstring::npos || text.starts_with(L"\\\\?\\") || text.starts_with(L"\\\\.\\") || text.starts_with(L"//")) return false;
    std::error_code error;
    return folder ? std::filesystem::is_directory(path, error) : std::filesystem::is_regular_file(path, error);
}

bool ShowFile(const std::filesystem::path& file) {
    if (!IsShowable(file, false)) return false;
    const Com com;
    const Item item(ILCreateFromPathW(file.c_str()));
    return item && SUCCEEDED(SHOpenFolderAndSelectItems(item.get(), 0, nullptr, 0));
}

bool ShowFolder(const std::filesystem::path& folder) {
    if (!IsShowable(folder, true)) return false;
    const Com com;
    const Item item(ILCreateFromPathW(folder.c_str()));
    if (!item) return false;
    // By what it is and not by its name, so nothing is looked up for it.
    SHELLEXECUTEINFOW open{};
    open.cbSize = sizeof(open);
    open.fMask = SEE_MASK_IDLIST | SEE_MASK_NOASYNC | SEE_MASK_FLAG_NO_UI;
    open.lpVerb = L"explore";
    open.lpIDList = item.get();
    open.nShow = SW_SHOWNORMAL;
    return ShellExecuteExW(&open) != FALSE;
}

std::optional<std::filesystem::path> ChooseFolder(HWND window, const std::wstring& title, const std::filesystem::path& from) {
    const Com com;
    ComPtr<IFileOpenDialog> dialog;
    ComPtr<IShellItem> begin, chosen;
    FILEOPENDIALOGOPTIONS options = 0;
    if (FAILED(CoCreateInstance(CLSID_FileOpenDialog, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&dialog))) || FAILED(dialog->GetOptions(&options)) ||
        FAILED(dialog->SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_DONTADDTORECENT)) || FAILED(dialog->SetTitle(title.c_str())))
        return std::nullopt;
    if (IsShowable(from, true) && SUCCEEDED(SHCreateItemFromParsingName(from.c_str(), nullptr, IID_PPV_ARGS(&begin)))) dialog->SetFolder(begin.Get());
    choosing = GetCurrentThreadId();
    const HRESULT shown = dialog->Show(window);
    choosing = 0;
    wchar_t* path = nullptr;
    if (FAILED(shown) || FAILED(dialog->GetResult(&chosen)) || FAILED(chosen->GetDisplayName(SIGDN_FILESYSPATH, &path))) return std::nullopt;
    const std::filesystem::path folder(path);
    CoTaskMemFree(path);
    return folder;
}

void EndChoosing() {
    if (const DWORD thread = choosing) EnumThreadWindows(thread, [](HWND window, LPARAM) -> BOOL { return PostMessageW(window, WM_COMMAND, IDCANCEL, 0), TRUE; }, 0);
}

}  // namespace cx::host
