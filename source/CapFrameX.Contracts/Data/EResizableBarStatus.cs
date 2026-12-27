namespace CapFrameX.Contracts.Data
{
    /// <summary>
    /// Resizable BAR of the selected adapter as one answer, from the PCI, Direct3D and Vulkan readings.
    /// </summary>
    public enum EResizableBarStatus
    {
        Unknown,
        Enabled,

        /// <summary>Only one of Direct3D and Vulkan uses it.</summary>
        Partial,
        Disabled,

        /// <summary>
        /// The adapter is an integrated GPU. Its memory is the system memory, which the CPU reaches
        /// without a BAR.
        /// </summary>
        NotApplicable
    }
}
