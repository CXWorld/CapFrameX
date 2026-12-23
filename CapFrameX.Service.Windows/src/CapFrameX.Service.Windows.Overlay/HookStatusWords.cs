#nullable enable

using System;
using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Contracts.Overlay;
using CapFrameX.OSD.Integration;

namespace CapFrameX.Service.Windows.Overlay;

/// <summary>
/// 1.9's status of the hook in the service's words: what became of the overlay, and what the user can do about it. 1.9's own
/// text is in the log; where only it knows the reason, the reason is taken out of it.
/// </summary>
internal static partial class HookStatusWords
{
    /// <summary>How long a hook that waits for another CapFrameX is given to find this one: it looks every two seconds.</summary>
    internal static readonly TimeSpan DormantPatience = TimeSpan.FromSeconds(8);

    /// <summary>What a game says that shows nothing.</summary>
    internal const string NoPictures = "The game shows no new pictures at the moment.";

    /// <summary>Says it.</summary>
    /// <param name="status">What the manager says of a game with Direct3D, while the overlay is wanted there.</param>
    /// <param name="native">What the hook in the game says; <c>null</c> without one.</param>
    /// <param name="dormant">For how long that hook has been waiting for its CapFrameX.</param>
    public static HookOverlayStatus Describe(HookOverlayStatus status, NativeHookStatusSnapshot? native, TimeSpan dormant)
    {
        var flags = native?.Flags ?? default;

        return status.State switch
        {
            EHookOverlayStatus.Active => Say(EHookOverlayStatus.Active, null),

            EHookOverlayStatus.RestartPending => Say(
                EHookOverlayStatus.RestartPending,
                flags.HasFlag(NativeHookStatusFlags.EarlyInjectionRequired)
                    ? "The overlay has to be in this game before its frame generation starts. Restart the game while CapFrameX is running."
                    : "The overlay found no way to draw in this game yet and tries another one at its next start. Restart the game while CapFrameX is running."),

            EHookOverlayStatus.Unavailable or EHookOverlayStatus.Blocked or EHookOverlayStatus.Error => Say(EHookOverlayStatus.Unavailable, Failure(status, native)),

            _ when dormant >= DormantPatience => Say(
                EHookOverlayStatus.Blocked, "The overlay of an older CapFrameX is still in this game, and does not draw for this one. Restart the game."),

            EHookOverlayStatus.Probing => Say(EHookOverlayStatus.Probing, Probing(status.Detail)),

            // Nothing is tried any more, and another program shows the pictures. It ends where the user switches that off.
            EHookOverlayStatus.Initializing when flags.HasFlag(NativeHookStatusFlags.ForeignPresenter) => Say(EHookOverlayStatus.Unavailable, Presenter(native!.Value)),

            EHookOverlayStatus.Idle => Say(EHookOverlayStatus.Idle, flags.HasFlag(NativeHookStatusFlags.Dormant) ? Arriving : NoPictures),

            EHookOverlayStatus.Injecting or EHookOverlayStatus.Injected or EHookOverlayStatus.Initializing => Say(EHookOverlayStatus.Initializing, Arriving),

            // Wanted there and not drawn yet: what is said while it is switched off is not asked here.
            _ => Say(EHookOverlayStatus.Waiting, Waiting(status.Detail)),
        };

        HookOverlayStatus Say(EHookOverlayStatus state, string? detail) => new(
            state, status.ProcessId, status.Runtime, detail, status.HeartbeatAgeMilliseconds,
            renderResolution: status.RenderResolution, renderApi: status.RenderApi);
    }

    private const string Arriving = "The overlay is on its way into the game.";

    private static string? Waiting(string? detail)
    {
        if (detail is null)
        {
            return null;
        }

        if (Delay().Match(detail) is { Success: true } delay)
        {
            return $"The overlay may not come into this game right at its start; it does in {delay.Groups[1].Value} s.";
        }

        return detail.Contains("DXGI injection suppressed", StringComparison.Ordinal)
            ? "The game uses Vulkan as well. The overlay waits to see which way the game shows its pictures."
            : null;
    }

    private static string Probing(string? detail) =>
        Stage().Match(detail ?? string.Empty) is { Success: true } stage && stage.Groups[2].Value != "1"
            ? $"The overlay tries ways to draw in this game: {stage.Groups[1].Value} of {stage.Groups[2].Value}."
            : "The overlay is in the game and makes sure that it can draw there.";

    private static string Presenter(in NativeHookStatusSnapshot native) =>
        HookOverlayStatusEvaluator.DescribeFrameGenerationTechnology(native.FgTechnology) is { } technology
            ? $"The game's frame generation ({technology}) shows the pictures itself, and the overlay cannot draw in them."
            : "The game's frame generation shows the pictures itself, and the overlay cannot draw in them.";

    private static string Failure(HookOverlayStatus status, NativeHookStatusSnapshot? native)
    {
        if (native is { } hook && hook.Flags.HasFlag(NativeHookStatusFlags.ForeignPresenter))
        {
            return Presenter(hook);
        }

        var reason = Reason(status.Detail);

        return Injection().Match(reason) is { Success: true } injection
            ? $"The overlay could not be brought into the game: {injection.Groups[1].Value}."
            : string.Create(CultureInfo.InvariantCulture, $"The overlay cannot draw in this game: {reason}.");
    }

    /// <summary>The reason in one of 1.9's texts, without the process before it and what 1.9 makes of it behind it.</summary>
    internal static string Reason(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return "no reason is known";
        }

        var match = Frame().Match(detail);

        return (match.Success ? match.Groups[1].Value : detail).Trim().TrimEnd('.');
    }

    [GeneratedRegex(@"^PID \d+, [^:]+: (.*?)(?:; the (?:in-game|hook-free) overlay [^;]*)?$", RegexOptions.Singleline)]
    private static partial Regex Frame();

    [GeneratedRegex(@"^in-game hook injection failed \((.*)\)$", RegexOptions.Singleline)]
    private static partial Regex Injection();

    [GeneratedRegex(@"compatibility stage (\d+)/(\d+)")]
    private static partial Regex Stage();

    [GeneratedRegex(@"delays injection for (\d+) more seconds")]
    private static partial Regex Delay();
}
