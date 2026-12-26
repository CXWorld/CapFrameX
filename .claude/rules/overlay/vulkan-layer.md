---
paths:
  - "source/**/*VulkanLayer*"
  - "scripts/*VulkanLayer*"
  - "source/**/HookOverlayManager.Vulkan.cs"
  - "source/**/HookVulkan*.cs"
  - "source/**/VulkanActivityProbe*.cs"
  - "source/**/AdministratorOnlyPath*.cs"
  - "source/CapFrameXInstaller/Product.wxs"
  - "external/CapFrameX.OSD-prebuilt/native/vk/**"
---

# Vulkan layer

## Vulkan titles: implicit layer instead of injection

Vulkan games present through the driver's ICD, so the DXGI Present hook never fires. They are served by an implicit loader layer (`VK_LAYER_CAPFRAMEX_overlay`) staged one folder per bitness — `vulkan\cfx_osd_vklayer.dll` and `vulkan\x86\cfx_osd_vklayer.dll`, mirroring the hook's `hook\` / `hook\x86\` split. Both manifests are byte-identical; `library_path` inside them is relative, so only the folder decides which DLL the loader picks up. The x86 layer comes from its own CMake tree in the OSD repo (`vk_layer`, `cmake -B build-x86 -A Win32`).

The current installer defaults to `C:\Program Files\CapFrameX`: the x64 layer and its `cfx_osd_vklayer.json` manifest go in `C:\Program Files\CapFrameX\vulkan`, and the x86 pair goes in `C:\Program Files\CapFrameX\vulkan\x86`. `Program Files (x86)\CapFrameX` is the legacy install location. Before updating a runtime layer, inspect the manifest paths in both HKLM registry views; development registrations may point at build outputs, and updating those outputs does not update the installed DLLs.

The layer's version is the manifest's `implementation_version`, which the Info tab (`VulkanLayerRegistrationProbe`) and `vulkaninfo` show; the DLL carries none. It rises by one for every release whose layer differs from the previous release's: 1 up to 1.9.2, 2 in 1.9.3, 3 from the release after it on. Raise it in the OSD repo's `vk_layer/cfx_osd_vklayer.json` and in both prebuilt copies of that file, which stay byte-identical. Up to 1.9.2 the manifest was named `cfx_osd_vklayer_v1.json`; nothing read the suffix, the loader identifies the layer by the name inside. The installer's purge (`PurgeVulkanLayers`), the Info tab (`VulkanLayerRegistrationProbe.IsCapFrameXManifestName`) and both registration scripts recognize a registration of either name by the prefix `cfx_osd_vklayer`, so an update from 1.9.2 and a rollback to it end with one registration per view. A changed manifest name or path needs new GUIDs for the two registry components in `Product.wxs`, whose key paths are the value names.

Registration is bitness-scoped and this is load-bearing: the loader identifies a layer by the NAME in its manifest, so a manifest reachable by processes that cannot load its DLL **shadows** the correct registration and disables the layer for that bitness. `CapFrameXInstaller` therefore ships one component per bitness — `Bitness="always64"` for the 64-bit view, `Bitness="always32"` for `WOW6432Node`. The 32-bit one is anchored to `TARGETDIR`, not `INSTALLFOLDER`, because ICE80 rejects a 32-bit component in a directory below `ProgramFiles64Folder`.

**Never register the layer in HKCU** (the OSD repo's `register_layer.cmd` uses HKLM only and purges HKCU leftovers). HKCU is user-controlled, so the loader ignores it for targets started elevated — e.g. a game launched from a Visual Studio that debugs the admin-only `CapFrameX.exe` — and it is not split by bitness, so it also triggers the shadowing above. Both failure modes are silent and look exactly like "this game has no Vulkan": `VulkanActivityProbe` finds no renderer-state mapping, `VulkanLayerModuleProbe` finds no layer module, and `HookOverlayManager` correctly concludes DXGI and injects the hook into a Vulkan title — where the in-game arbiter denies its renderer lease and the status parks on `Initializing` until it turns `Unavailable`.

On an `_SRGB` swapchain the layer up to 1.9.3 showed the panel washed out: the attachment encodes what
the shader writes, and the panel is encoded already. Layer version 3 (2026-12-18) decodes it first.
Measured with the OSD repo's `cfx_vk_host --srgb --bright --screenshot` on an Intel Arc B390: 99.2 % of
the panel's pixels differed by more than 24 of 255 from the same panel on a UNORM swapchain, now 0.6 %.
Version 3 also keeps the text moving in every window of a process with several swapchains, makes an
image's view at its first composite (deferred swapchain memory) and lets the compute route wait for the
game's frame before its first barrier. All four come from the 2.0 line. On 1.9 one game ran with them,
Doom: The Dark Ages on that PC (2026-12-18, about four minutes, on the compute route, with FSR frame
generation, no failure); it uses no `_SRGB` swapchain. To test a layer in a game without registering it,
start the game with `VK_ADD_IMPLICIT_LAYER_PATH` naming the folder of its DLL and manifest.
Measurements: `external/CapFrameX.OSD-prebuilt/README.md`, entry of 2026-12-18; rules: the OSD repo's
CLAUDE.md, "Vulkan overlay layer".

## Portable version: layer registration at startup

Portable extraction writes no registry values. In portable mode `App` schedules
`PortableVulkanLayerPrompt` at `ApplicationIdle`; it asks `PortableVulkanLayerCheck` (CapFrameX.Overlay)
whether games of both bitnesses load the layers of the app's own `vulkan` folder: every registration
the loader of that bitness reads (`VulkanLayerRegistrationProbe.VisibleTo`) must be in its HKLM view
and name the own manifest or a DLL with the same SHA-256, so an installed CapFrameX of the same build
needs nothing. Otherwise it offers `Install` (nothing registered) or `Update` and, on Yes, runs
`vulkan\Register-CapFrameXVulkanLayer.ps1` (source in `CapFrameX.OSD.Integration`, Windows PowerShell
5.1, started by `VulkanLayerRegistrationScript` without UAC since CapFrameX is elevated): it enables the
own manifests per view, disables every other enabled CapFrameX registration (DWORD 1, so an installer
repair restores it) and removes HKCU entries, then CapFrameX checks again and publishes
`AppMessages.VulkanLayerRegistrationChanged`, which makes the Info tab read the layer status again:
it is the startup page, so no navigation refreshes it while the prompt runs. A No stores
`DeclinedPortableVulkanLayerSignature`, a hash over the own layer DLLs (not their
folder, since a copy is registered) and the visible registrations, so the prompt returns only once one of them changes. The MSI excludes the script; CI requires it in the app
output; release signing signs it like every `.ps1`. Keep its registration rules in step with the
probe and the installer's purge. What gets registered is never the app's own `vulkan` folder but a copy
in `%ProgramData%\CapFrameX\VulkanLayer\<content hash>` (`PortableVulkanLayerCopy`), and the script of
the copy registers it: every Vulkan process, elevated ones and those of other users included, loads a
registered layer, and the script runs elevated, while the portable version may run from Downloads or the
Desktop, where any program of the user can replace files. The copy takes over `%ProgramData%\CapFrameX`
and `VulkanLayer` (owner Administrators, a protected ACL: Administrators and SYSTEM change, users and app
containers read), replaces a folder that is no exact copy, compares every file by SHA-256, refuses links
and checks the result with `AdministratorOnlyPath`; other copies are removed
only after the script succeeded and the registry names the new one (`PortableVulkanLayerRegistration`),
since a failed script restores the former registration, whose files have to exist still. Until 2026-12-16 the app folder itself was registered. Tests: `PortableVulkanLayerCheckTest` (runs
the script with `-ValidateOnly`), `PortableVulkanLayerCopyTest`, `AdministratorOnlyPathTest`.

Registration and copy outlive the portable folder, so the "Vulkan layer" tile of the Info tab has a delete
button while HKLM names a manifest below the copy root or in the app's own `vulkan` folder. It publishes
`AppMessages.UnregisterVulkanLayer`; `PortableVulkanLayerPrompt.UnregisterAsync` runs the copy's script with
`-Unregister -LayerFolder <own vulkan folder>`, deletes every copy and stores the declined signature, or the
next start would offer the registration again. Registrations of an installation stay as they are, a disabled
one included: only its repair enables it. `PortableVulkanLayerRegistrationTest` runs the script with HKLM
redirected to a key below HKCU (`RegOverridePredefKey`, for that process alone).
