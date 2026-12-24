#include "file_manager.h"

#include <commctrl.h>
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

std::optional<std::filesystem::path> Ask(IFileDialog& dialog, HWND window, FILEOPENDIALOGOPTIONS more) {
    FILEOPENDIALOGOPTIONS options = 0;
    ComPtr<IShellItem> chosen;
    if (FAILED(dialog.GetOptions(&options)) || FAILED(dialog.SetOptions(options | more | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_DONTADDTORECENT))) return std::nullopt;
    choosing = GetCurrentThreadId();
    const HRESULT shown = dialog.Show(window);
    choosing = 0;
    wchar_t* path = nullptr;
    if (FAILED(shown) || FAILED(dialog.GetResult(&chosen)) || FAILED(chosen->GetDisplayName(SIGDN_FILESYSPATH, &path))) return std::nullopt;
    const std::filesystem::path answer(path);
    CoTaskMemFree(path);
    return answer;
}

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
    ComPtr<IFileDialog> dialog;
    ComPtr<IShellItem> begin;
    if (FAILED(CoCreateInstance(CLSID_FileOpenDialog, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&dialog))) || FAILED(dialog->SetTitle(title.c_str()))) return std::nullopt;
    if (IsShowable(from, true) && SUCCEEDED(SHCreateItemFromParsingName(from.c_str(), nullptr, IID_PPV_ARGS(&begin)))) dialog->SetFolder(begin.Get());
    return Ask(*dialog.Get(), window, FOS_PICKFOLDERS);
}

std::optional<std::filesystem::path> ChooseWhereToSave(HWND window, const std::wstring& name, const std::wstring& ending) {
    const Com com;
    ComPtr<IFileDialog> dialog;
    ComPtr<IShellItem> documents;
    std::wstring kind = ending, pattern = L"*." + ending;
    CharUpperW(kind.data());
    const COMDLG_FILTERSPEC types[]{{kind.c_str(), pattern.c_str()}};
    if (FAILED(CoCreateInstance(CLSID_FileSaveDialog, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&dialog))) || FAILED(dialog->SetFileTypes(1, types)) || FAILED(dialog->SetDefaultExtension(ending.c_str())) ||
        FAILED(dialog->SetFileName(name.c_str())))
        return std::nullopt;
    // Where nothing was saved before; after that Windows begins in the folder of the last time.
    if (SUCCEEDED(SHGetKnownFolderItem(FOLDERID_Documents, KF_FLAG_DEFAULT, nullptr, IID_PPV_ARGS(&documents)))) dialog->SetDefaultFolder(documents.Get());
    return Ask(*dialog.Get(), window, FOS_OVERWRITEPROMPT);
}

void EndChoosing() {
    const DWORD thread = choosing;
    if (thread == 0) return;
    EnumThreadWindows(thread, [](HWND window, LPARAM of) -> BOOL {
        PostMessageW(window, WM_COMMAND, IDCANCEL, 0);
        // A question of the dialog itself, as whether to replace a file: a task dialog that knows "Yes" and "No" and no "Cancel". Not for the dialog, which
        // has another meaning for that message.
        if (const HWND owner = GetWindow(window, GW_OWNER); owner && GetWindowThreadProcessId(owner, nullptr) == static_cast<DWORD>(of)) PostMessageW(window, TDM_CLICK_BUTTON, IDNO, 0);
        return TRUE;
    }, static_cast<LPARAM>(thread));
}

}  // namespace cx::host
