# CapFrameX 1.9.3.3

This build updates CapFrameX 1.9.3 with four fixes. Everything else is unchanged; the [1.9.3 notes](ReleaseNotes-1.9.3.md) describe the features and the requirements, among them the [.NET 11 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/11.0).

- **Overlay preview:** "Preview" on the Overlay page shows the in-game and the hook-free overlay again. It could stay empty when the preview program was on the ignore list or another program had been detected before. Opening the preview now takes the program off the ignore list, and with the hook-free overlay its window opens where the overlay is shown.
- **Hook-free overlay:** CapFrameX no longer crashes when the overlay starts on a PC with an old Visual C++ runtime (seen with 14.28 and 14.30).
- **Setup** installs the current Visual C++ runtime and updates an older one. Before, it accepted any version.
- **DDR4 memory:** the modules are found again at every start. After the first detection they could be missing until the PC was switched off.
