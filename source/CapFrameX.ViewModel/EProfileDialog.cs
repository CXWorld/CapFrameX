namespace CapFrameX.ViewModel
{
    /// <summary>What the dialog of the overlay profiles asks or says.</summary>
    internal enum EProfileDialog
    {
        /// <summary>Unsaved changes, before another profile is loaded.</summary>
        Switch,
        /// <summary>A copy would replace another profile.</summary>
        Replace,
        SaveFailed
    }
}
