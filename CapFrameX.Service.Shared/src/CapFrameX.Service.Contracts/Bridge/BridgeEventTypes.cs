namespace CapFrameX.Service.Contracts.Bridge;

public static class BridgeEventTypes
{
    public const string AppHeartbeat = "app.heartbeat";
    public const string CaptureStatusChanged = "capture.statusChanged";

    /// <summary>The run history changed; the payload is the history as it now is.</summary>
    public const string CaptureHistoryChanged = "capture.historyChanged";
    public const string SensorsSnapshot = "sensors.snapshot";
    public const string SensorsDeviceChanged = "sensors.deviceChanged";
    public const string RecordsChanged = "records.changed";

    /// <summary>The import in the background got further, or ended. Carries an <c>ImportRunDto</c>.</summary>
    public const string ImportChanged = "import.changed";

    /// <summary>
    /// The user changed a setting. The payload is the settings as they now are, so a client that
    /// did not make the change does not have to ask.
    /// </summary>
    public const string SettingsChanged = "settings.changed";

    /// <summary>A saved comparison set was created, changed or deleted; the payload names it.</summary>
    public const string ComparisonsChanged = "comparisons.changed";

    /// <summary>
    /// The overlay changed: another design, shown or hidden, another target, or what became of it
    /// there. Carries an <c>OverlayStateDto</c>.
    /// </summary>
    public const string OverlayStateChanged = "overlay.stateChanged";

    /// <summary>One of the user's overlay profiles was created, changed or deleted; the payload names it.</summary>
    public const string OverlayProfilesChanged = "overlay.profilesChanged";

    /// <summary>An editing session of an overlay design changed or ended. Carries an <c>OverlayEditorChangedDto</c>.</summary>
    public const string OverlayEditorChanged = "overlay.editorChanged";

    /// <summary>There is an update, or the one being fetched got further. Carries an <c>UpdatesDto</c>.</summary>
    public const string UpdatesChanged = "updates.changed";

    /// <summary>The power measurement began, ended or failed. Carries a <c>PowerStatusDto</c>.</summary>
    public const string PowerChanged = "power.changed";
}
