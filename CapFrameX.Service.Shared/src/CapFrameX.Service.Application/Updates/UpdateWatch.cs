using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Updates;

/// <summary>
/// Looks for updates by itself, where the user has not switched that off: soon after the start, and once a day while the service runs. And removes what the
/// last one left.
/// </summary>
/// <param name="updates">Where to look.</param>
/// <param name="installer">Whether there is any use in it.</param>
/// <param name="settings">Whether the user wants it.</param>
/// <param name="logger">Hears of what nobody foresaw.</param>
/// <param name="time">The clock.</param>
public sealed class UpdateWatch(AppUpdates updates, IUpdateInstaller installer, SettingsStore settings, ILogger<UpdateWatch> logger, TimeProvider? time = null)
    : BackgroundService
{
    /// <summary>Not while everything else starts, which a game may wait for.</summary>
    public static readonly TimeSpan After = TimeSpan.FromSeconds(30);

    /// <summary>The service runs for days.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(24);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!installer.Availability.IsAvailable)
        {
            return;
        }

        var clock = time ?? TimeProvider.System;

        try
        {
            await Task.Delay(After, clock, stoppingToken);
            updates.Tidy();

            for (; ; await Task.Delay(Every, clock, stoppingToken))
            {
                if (settings.Current.Updates is { Automatic: true })
                {
                    await updates.CheckAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The service ends.
        }
        catch (UpdateRefusedException exception)
        {
            logger.LogInformation("No updates are looked for: {Reason}", exception.Message);
        }
    }
}
