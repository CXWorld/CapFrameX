#include "installation.h"

#include <windows.h>
#include <shlobj_core.h>

namespace cx::service {

std::optional<Installation> Installation::Of(const std::filesystem::path& host) { return WithService(host / "service"); }

std::optional<Installation> Installation::WithService(const std::filesystem::path& service) {
    Installation found;
    found.service = service;
    found.starter = service / "CapFrameX.Service.Start.exe";

    // As PortableMode and WindowsAppPaths of the service decide it.
    std::error_code error;
    if (std::filesystem::is_regular_file(service / "portable.json", error)) {
        found.portable = true;
        found.runtime = service / "run";
        return found;
    }

    wchar_t* local = nullptr;
    const bool known = SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, KF_FLAG_DONT_VERIFY, nullptr, &local));
    if (known) found.runtime = std::filesystem::path(local) / "CapFrameX" / "run";
    CoTaskMemFree(local);
    return known ? std::optional(found) : std::nullopt;
}

}  // namespace cx::service
