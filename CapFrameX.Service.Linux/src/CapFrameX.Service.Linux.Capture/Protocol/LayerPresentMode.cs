namespace CapFrameX.Service.Linux.Capture.Protocol;

/// <summary>
/// A <c>VkPresentModeKHR</c> as a frame names it, with what it says about the swap chain.
/// </summary>
/// <remarks>
/// The mode is what the application asked for when it created the swap chain; the layer reads it
/// from the create call, and a driver may not grant anything else. The sync interval and the
/// tearing follow from the mode's definition: <c>IMMEDIATE</c> and <c>MAILBOX</c> do not wait for
/// the vertical blank, <c>FIFO</c> and <c>FIFO_RELAXED</c> do; <c>IMMEDIATE</c> tears, and
/// <c>FIFO_RELAXED</c> does when a frame is late. Of any other mode - the shared ones, extensions
/// to come - only the number is known.
/// </remarks>
/// <param name="Name">
/// The mode's name without Vulkan's prefix and suffix (<c>FIFO</c>), or <c>VkPresentModeKHR(n)</c>
/// for a number this service does not know.
/// </param>
/// <param name="SyncInterval">Vertical blanks a present waits for; <c>null</c> when unknown.</param>
/// <param name="AllowsTearing">Whether a present may tear; <c>null</c> when unknown.</param>
public sealed record LayerPresentMode(string Name, int? SyncInterval, bool? AllowsTearing)
{
    /// <summary><c>VK_PRESENT_MODE_IMMEDIATE_KHR</c>.</summary>
    public static LayerPresentMode Immediate { get; } = new("IMMEDIATE", 0, true);

    /// <summary><c>VK_PRESENT_MODE_MAILBOX_KHR</c>.</summary>
    public static LayerPresentMode Mailbox { get; } = new("MAILBOX", 0, false);

    /// <summary><c>VK_PRESENT_MODE_FIFO_KHR</c>.</summary>
    public static LayerPresentMode Fifo { get; } = new("FIFO", 1, false);

    /// <summary><c>VK_PRESENT_MODE_FIFO_RELAXED_KHR</c>.</summary>
    public static LayerPresentMode FifoRelaxed { get; } = new("FIFO_RELAXED", 1, true);

    /// <summary>The mode a <c>VkPresentModeKHR</c> value stands for.</summary>
    /// <param name="value">The value as the layer read it from the swap chain's creation.</param>
    public static LayerPresentMode From(uint value) => value switch
    {
        0 => Immediate,
        1 => Mailbox,
        2 => Fifo,
        3 => FifoRelaxed,
        _ => new LayerPresentMode($"VkPresentModeKHR({value})", null, null),
    };
}
