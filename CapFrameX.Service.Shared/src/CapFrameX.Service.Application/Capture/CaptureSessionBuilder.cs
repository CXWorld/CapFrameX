using System.Security.Cryptography;
using System.Text;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Frames;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// Turns the frames of a cut capture into a run of the CapFrameX record format.
/// </summary>
/// <remarks>
/// The arrays are filled the way CapFrameX 1.x fills them from PresentMon's rows
/// (<c>RecordManager.ConvertPresentDataLinesToSessionRun</c>), so 1.9.x reads a 2.0 record like one
/// of its own: a value the source did not deliver is 0, except the animation error, which 1.x leaves
/// NaN, and the PC latency, NaN for a frame without one where the source measures it at all.
/// </remarks>
public static class CaptureSessionBuilder
{
    private static readonly Dictionary<string, int> PresentModes = Enum.GetValues<EPresentMode>()
        .ToDictionary(Description, mode => (int)mode, StringComparer.Ordinal);

    /// <summary>Builds one run.</summary>
    /// <param name="frames">The frames, their times rebased onto the first (<see cref="CaptureWindow"/>).</param>
    /// <param name="source">The frame source, which is written into the run.</param>
    public static SessionRun BuildRun(IReadOnlyList<FrameSample> frames, FrameSourceInfo source)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(source);

        var count = frames.Count;
        var tracksLatency = source.AvailableMetrics.HasFlag(FrameMetrics.PcLatency);
        var data = new SessionCaptureData(count)
        {
            AnimationError = Enumerable.Repeat(double.NaN, count).ToArray(),
            // Empty without a single answer, as 1.x writes it.
            FrameWarpDetected = frames.Any(frame => frame.FrameWarpDetected is not null)
                ? [.. frames.Select(frame => frame.FrameWarpDetected)]
                : [],
        };

        for (var i = 0; i < count; i++)
        {
            var frame = frames[i];

            data.TimeInSeconds[i] = frame.TimeInSeconds;
            data.MsBetweenPresents[i] = frame.MsBetweenPresents;
            data.MsInPresentAPI[i] = frame.MsInPresentApi ?? 0;
            data.MsBetweenDisplayChange[i] = frame.MsBetweenDisplayChange ?? 0;
            data.MsUntilRenderComplete[i] = frame.MsUntilRenderComplete ?? 0;
            data.MsUntilDisplayed[i] = frame.MsUntilDisplayed ?? 0;
            data.PresentMode[i] = frame.PresentMode is { } mode && PresentModes.TryGetValue(mode, out var value) ? value : 0;
            data.AllowsTearing[i] = frame.AllowsTearing == true ? 1 : 0;
            data.SyncInterval[i] = frame.SyncInterval ?? 0;
            data.Dropped[i] = frame.Dropped ?? false;
            data.FrameType[i] = frame.FrameType ?? string.Empty;
            data.PcLatency[i] = tracksLatency ? frame.MsPcLatency ?? double.NaN : 0;
            data.AnimationError[i] = frame.MsAnimationError ?? double.NaN;
            data.GpuActive[i] = frame.MsGpuBusy ?? 0;
            data.CpuActive[i] = frame.MsCpuBusy ?? 0;
        }

        return new SessionRun
        {
            Hash = Hash(frames),
            // The source, so analysis can name the reason for a missing metric (architecture plan 3.3).
            PresentMonRuntime = $"{source.Name} {source.Version}".Trim(),
            CaptureData = data,
            // Sensor data is not the capture's to write; a sensor log fills this when one ran.
            SensorData2 = null,
        };
    }

    /// <summary>What most of the frames were drawn with ("DXGI", "Vulkan"), or <c>null</c> where none says it.</summary>
    /// <param name="frames">The frames of a capture.</param>
    public static string? GraphicsApi(IEnumerable<FrameSample> frames) => MostFrequent(frames.Select(frame => frame.Runtime));

    /// <summary>
    /// How most of the frames were presented, where the record format has no number for it: Vulkan's modes ("FIFO"). <c>null</c> for
    /// PresentMon's, which are in the run.
    /// </summary>
    /// <param name="frames">The frames of a capture.</param>
    public static string? PresentationMode(IEnumerable<FrameSample> frames) =>
        MostFrequent(frames.Select(frame => frame.PresentMode)) is { } mode && !PresentModes.ContainsKey(mode) ? mode : null;

    private static string? MostFrequent(IEnumerable<string?> names) => names
        .Where(name => !string.IsNullOrWhiteSpace(name))
        .GroupBy(name => name, StringComparer.Ordinal)
        .MaxBy(group => group.Count())?.Key;

    /// <summary>
    /// A fingerprint of the frames, so two copies of one run are recognised as one. Over the frame
    /// times and their start times; 1.x hashed PresentMon's text rows, which 2.0 does not keep.
    /// </summary>
    private static string Hash(IReadOnlyList<FrameSample> frames)
    {
        var builder = new StringBuilder(frames.Count * 24);

        foreach (var frame in frames)
        {
            builder.Append(frame.TimeInSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                .Append(',')
                .Append(frame.MsBetweenPresents.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                .Append('\n');
        }

        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static string Description(EPresentMode mode)
    {
        var member = typeof(EPresentMode).GetField(mode.ToString());
        var attribute = member?.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
            .OfType<System.ComponentModel.DescriptionAttribute>()
            .FirstOrDefault();

        return attribute?.Description ?? mode.ToString();
    }
}
