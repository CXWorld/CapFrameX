#pragma once

#include <windows.h>

#include <filesystem>
#include <optional>
#include <string>

// The Explorer, for what the service named, and the dialog the user chooses a folder in. Nothing is ever run or opened by its ending. Each may take a while:
// not for the thread of a window.
namespace cx::host {

// Whether this is a file, or a folder, by a full path: nothing else has a name the Explorer is given, not one of the shell's own places either.
bool IsShowable(const std::filesystem::path& path, bool folder);

// Its folder, with the file selected.
bool ShowFile(const std::filesystem::path& file);
bool ShowFolder(const std::filesystem::path& folder);

// What the user chose, beginning at `from` where there is that folder. Not by CEF's own dialogs: for a folder the button says "Upload" and no answer comes, and
// the one for a file to save does not come at all (seen with 160).
std::optional<std::filesystem::path> ChooseFolder(HWND window, const std::wstring& title, const std::filesystem::path& from);
// Where a file goes, which the user is asked for with this name; its ending without the dot. Windows asks before it replaces another.
std::optional<std::filesystem::path> ChooseWhereToSave(HWND window, const std::wstring& name, const std::wstring& ending);
// Has either end as by its "Cancel", from another thread. Once is not enough for one that is only coming up.
void EndChoosing();

}  // namespace cx::host
