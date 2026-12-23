using CapFrameX.Service.Application.Demand;
using CapFrameX.Service.Application.Telemetry;
using CapFrameX.Service.Contracts.Frames;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// What the sensors of a design read just before it is seen. A hidden overlay has nothing read, so without this one that is shown
/// again would have gaps for names and sensors until the first read is done.
/// </summary>
/// <param name="Sensors">The sensors of this machine.</param>
/// <param name="Gpu">The GPU the readings are of, as far as it is known.</param>
/// <param name="Readings">What was read.</param>
internal sealed record OverlayHeadStart(IReadOnlyList<SensorDescriptor> Sensors, string? Gpu, OverlayReadings Readings)
{
    /// <summary>The longest an overlay waits for it. One that takes longer is seen with gaps, which close with the read.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Reads the sensors of a design once. Not where they have to be looked for first, which takes seconds: then the overlay is
    /// seen without them, and they come when they are found.
    /// </summary>
    /// <param name="design">The design.</param>
    /// <param name="hub">The sensors.</param>
    /// <param name="demand">Where they are leased. The grace of a lease lasts until the overlay has its own.</param>
    /// <param name="frames">What the frame source delivers.</param>
    /// <param name="gpu">The GPU the target presents on, as far as it is known.</param>
    /// <param name="game">The keys the overlay's backend reads in the game.</param>
    /// <param name="frequency">Ticks per second of the hub's clock.</param>
    /// <param name="before">The readings of the design that is shown now.</param>
    public static async Task<OverlayHeadStart?> ReadAsync(
        OverlayDesign design,
        SensorHub hub,
        DemandRegistry demand,
        FrameMetrics frames,
        string? gpu,
        IReadOnlyCollection<string> game,
        long frequency,
        OverlayReadings? before)
    {
        if (hub.KnownSensors is not { } sensors)
        {
            return null;
        }

        var readings = new OverlayReadings(OverlayBinding.Create(design.Keys, sensors, frames, gpu, game), frequency, before);
        var wanted = readings.Binding.SensorIds;

        if (wanted.Count == 0)
        {
            return new OverlayHeadStart(sensors, gpu, readings);
        }

        // A read that is under way began before the leases, and the hub leaves this one out then. The next one has them.
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leases = wanted.Select(id => demand.Acquire(DemandKeys.Sensor(id), OverlayCoordinator.RefreshInterval)).ToArray();

        try
        {
            using var listener = hub.AddReadListener(values =>
            {
                readings.Take(values);

                if (wanted.All(id => values.Samples.Any(sample => sample.SensorId == id)))
                {
                    read.TrySetResult();
                }
            });

            // On the clock of the wall: it bounds what the hardware takes.
            _ = hub.ReadNowAsync();
            await Task.WhenAny(read.Task, Task.Delay(Patience));
        }
        finally
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }
        }

        return new OverlayHeadStart(sensors, gpu, readings);
    }
}
