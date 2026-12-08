using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Capture;
using CapFrameX.Service.Contracts.Settings;

namespace CapFrameX.Service.Application.Capture;

/// <summary>The capture settings as the capture reads them: current, and announced when they change.</summary>
public interface ICaptureSettings
{
    /// <summary>The settings as they are.</summary>
    CaptureSettingsDto Current { get; }

    /// <summary>Raised after a change, with the new settings.</summary>
    event Action<CaptureSettingsDto>? Changed;

    /// <summary>Changes them.</summary>
    /// <param name="patch">What to change.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>The faults, empty when the change was applied, and the settings as they now are.</returns>
    Task<(IReadOnlyList<string> Errors, CaptureSettingsDto Settings)> ApplyAsync(
        CaptureSettingsPatch patch,
        CancellationToken cancellationToken = default);
}

/// <summary>The capture section of the shared settings store.</summary>
/// <param name="store">The settings store, which persists the section with every other.</param>
public sealed class StoredCaptureSettings(SettingsStore store) : ICaptureSettings
{
    private Action<CaptureSettingsDto>? _changed;
    private bool _subscribed;

    /// <inheritdoc />
    public CaptureSettingsDto Current => store.Current.Capture ?? CaptureSettingsValidator.Describe(null);

    /// <inheritdoc />
    public event Action<CaptureSettingsDto>? Changed
    {
        add
        {
            lock (this)
            {
                if (!_subscribed)
                {
                    store.Changed += OnStoreChanged;
                    _subscribed = true;
                }

                _changed += value;
            }
        }

        remove
        {
            lock (this)
            {
                _changed -= value;
            }
        }
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<string> Errors, CaptureSettingsDto Settings)> ApplyAsync(
        CaptureSettingsPatch patch,
        CancellationToken cancellationToken = default)
    {
        var change = await store.ApplyAsync(new AppSettingsPatch(Capture: patch), cancellationToken);

        return (change.Errors, change.Settings.Capture ?? CaptureSettingsValidator.Describe(null));
    }

    private void OnStoreChanged(AppSettingsDto settings)
    {
        if (settings.Capture is { } capture)
        {
            _changed?.Invoke(capture);
        }
    }
}
