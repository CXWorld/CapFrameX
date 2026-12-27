namespace CapFrameX.Contracts.Sensor
{
    /// <summary>The GPU the adapter selection of the settings resolves to.</summary>
    public sealed class SelectedGpu
    {
        /// <summary>
        /// A Windows device ID with the PCI vendor and device (<c>VEN_8086&amp;DEV_B080</c>);
        /// <c>null</c> if the GPU could not be matched to a Windows display adapter.
        /// </summary>
        public string DeviceId { get; init; }

        /// <summary>Only <c>true</c> says something: a GPU of unknown type counts as a card.</summary>
        public bool IsIntegrated { get; init; }
    }
}
