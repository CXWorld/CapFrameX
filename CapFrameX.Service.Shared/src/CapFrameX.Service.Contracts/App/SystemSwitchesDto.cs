namespace CapFrameX.Service.Contracts.App;

/// <summary>What is switched on or off on this PC and changes what a game measures there, in the words a capture has for it.</summary>
/// <param name="ResizableBar"><c>Enabled</c>, <c>Partial</c>, <c>Disabled</c> or <c>Not applicable</c>; <c>null</c> where nobody could say, as with the others.</param>
/// <param name="HardwareScheduling">Hardware-accelerated GPU scheduling: <c>Enabled</c> or <c>Disabled</c>.</param>
/// <param name="GameMode">Windows' game mode: <c>Enabled</c> or <c>Disabled</c>.</param>
/// <param name="Complete">Whether the PC has said all it will. While not, it is worth asking again.</param>
public sealed record SystemSwitchesDto(string? ResizableBar, string? HardwareScheduling, string? GameMode, bool Complete);
