// Gives a program the icon and the version of another file: CEF's bootstrap those of the host.
//
//   cx-brand <bootstrap.exe> <CapFrameX.dll> <CapFrameX.exe>
//
// Everything else of the bootstrap stays as it is. It says no if the bootstrap brings a configuration for CEF's installer, which would let
// it fetch a browser from the web.
#include <windows.h>

#include <cstdio>
#include <vector>

namespace {

struct Resource {
    LPCWSTR type;
    std::vector<wchar_t> name;  // empty for a number
    WORD id = 0;
    WORD language = 0;
    LPCWSTR Name() const { return name.empty() ? MAKEINTRESOURCEW(id) : name.data(); }
};

std::vector<Resource> List(HMODULE module, LPCWSTR type) {
    std::vector<Resource> found;
    EnumResourceNamesW(module, type, [](HMODULE from, LPCWSTR kind, LPWSTR name, LONG_PTR list) -> BOOL {
        Resource resource{kind, {}, 0, 0};
        if (IS_INTRESOURCE(name)) resource.id = LOWORD(reinterpret_cast<ULONG_PTR>(name));
        else resource.name.assign(name, name + wcslen(name) + 1);
        EnumResourceLanguagesW(from, kind, name, [](HMODULE, LPCWSTR, LPCWSTR, WORD language, LONG_PTR value) -> BOOL {
            *reinterpret_cast<WORD*>(value) = language;
            return FALSE;
        }, reinterpret_cast<LONG_PTR>(&resource.language));
        reinterpret_cast<std::vector<Resource>*>(list)->push_back(std::move(resource));
        return TRUE;
    }, reinterpret_cast<LONG_PTR>(&found));
    return found;
}

int Fail(const wchar_t* what) {
    std::fwprintf(stderr, L"cx-brand: %ls (error %lu)\n", what, GetLastError());
    return 1;
}

}  // namespace

int wmain(int count, wchar_t** arguments) {
    if (count != 4) return Fail(L"cx-brand <bootstrap.exe> <CapFrameX.dll> <CapFrameX.exe>");
    constexpr DWORD asData = LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE;
    const HMODULE bootstrap = LoadLibraryExW(arguments[1], nullptr, asData);
    const HMODULE host = LoadLibraryExW(arguments[2], nullptr, asData);
    if (!bootstrap || !host) return Fail(L"cannot read the files");
    if (FindResourceW(bootstrap, L"CEF_INSTALLER_CONFIG", RT_RCDATA)) return Fail(L"this bootstrap is set up to install a browser");

    std::vector<Resource> old;
    for (const LPCWSTR type : {RT_GROUP_ICON, RT_ICON, RT_VERSION}) for (auto& resource : List(bootstrap, type)) old.push_back(std::move(resource));
    FreeLibrary(bootstrap);

    if (!CopyFileW(arguments[1], arguments[3], FALSE)) return Fail(L"cannot write the program");
    const HANDLE update = BeginUpdateResourceW(arguments[3], FALSE);
    if (!update) return Fail(L"cannot change the program");
    for (const auto& resource : old)
        if (!UpdateResourceW(update, resource.type, resource.Name(), resource.language, nullptr, 0)) return Fail(L"cannot take the old resources out");
    for (const LPCWSTR type : {RT_GROUP_ICON, RT_ICON, RT_VERSION}) {
        for (const auto& resource : List(host, type)) {
            const HRSRC place = FindResourceExW(host, type, resource.Name(), resource.language);
            const HGLOBAL data = place ? LoadResource(host, place) : nullptr;
            if (!data || !UpdateResourceW(update, type, resource.Name(), resource.language, LockResource(data), SizeofResource(host, place))) return Fail(L"cannot put the new resources in");
        }
    }
    if (!EndUpdateResourceW(update, FALSE)) return Fail(L"cannot finish the program");
    FreeLibrary(host);
    return 0;
}
