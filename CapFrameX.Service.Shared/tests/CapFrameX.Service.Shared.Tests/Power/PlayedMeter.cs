using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Time.Testing;

namespace CapFrameX.Service.Shared.Tests.Power;

/// <summary>A power measurement device on a clock that is moved by hand. The whole PC takes what card and processor take together.</summary>
public sealed class PlayedMeter(FakeTimeProvider time) : IPowerMeter
{
    private Action<PowerSample>? _take;
    private Action<string>? _ended;

    public PowerMeterOptions? Options { get; private set; }

    public Exception? Error { get; set; }

    public bool IsEnded { get; private set; }

    /// <summary>Now, on the clock of the frames.</summary>
    public double Seconds => (double)time.GetTimestamp() / time.TimestampFrequency;

    public string Id => "played";

    public string Name => "Played";

    public PlatformAvailability Availability => PlatformAvailability.Available;

    public bool NeedsPort => true;

    public IReadOnlyList<int> SampleMilliseconds { get; } = [10, 50, 100];

    public int DefaultSampleMilliseconds => 10;

    public IReadOnlyList<string> GetPorts() => ["COM3", "COM7"];

    public Task<IPowerMeasurement> StartAsync(PowerMeterOptions options, Action<PowerSample> take, Action<string> ended, CancellationToken cancellationToken = default)
    {
        if (Error is not null)
        {
            throw Error;
        }

        (Options, _take, _ended, IsEnded) = (options, take, ended, false);

        return Task.FromResult<IPowerMeasurement>(new Measurement(this));
    }

    /// <summary>Lets time pass, with a reading at every step.</summary>
    /// <param name="duration">How long.</param>
    /// <param name="watts">Card and processor, by the time of the reading.</param>
    public void Measure(TimeSpan duration, Func<double, (float Gpu, float Cpu)> watts)
    {
        var step = TimeSpan.FromMilliseconds(Options!.SampleMilliseconds);

        for (var left = duration; left > TimeSpan.Zero; left -= step)
        {
            var from = Seconds;
            time.Advance(step);
            MeasureFrom(from, step, watts);
        }
    }

    /// <summary>Hands over the readings of a time that has passed already.</summary>
    /// <param name="from">When it began.</param>
    /// <param name="duration">How long it was.</param>
    /// <param name="watts">Card and processor, by the time of the reading.</param>
    public void MeasureFrom(double from, TimeSpan duration, Func<double, (float Gpu, float Cpu)> watts)
    {
        var step = Options!.SampleMilliseconds;

        for (var at = 1; at <= duration.TotalMilliseconds / step; at++)
        {
            var seconds = from + ((at - 0.5) * step / 1000);
            var (gpu, cpu) = watts(seconds);
            _take!(new PowerSample(seconds, gpu, cpu, gpu + cpu));
        }
    }

    public void End(string why) => _ended!(why);

    private sealed class Measurement(PlayedMeter owner) : IPowerMeasurement
    {
        public IReadOnlyList<PowerRail> Rails { get; } = [new PowerRail("EPS 1", 12.05, 10, 120.5)];

        public double? DeviceRate => 979.2;

        public int? Lost => 3;

        public ValueTask DisposeAsync()
        {
            owner.IsEnded = true;

            return ValueTask.CompletedTask;
        }
    }
}
