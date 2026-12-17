using CapFrameX.Service.Linux.Telemetry.Helper;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>
/// The load of an Intel GPU from its PMU's engine counters, which the telemetry helper reads: how
/// long each engine was busy, whoever made it busy.
/// </summary>
/// <remarks>
/// <para>
/// i915 counts every engine's busy time (<c>rcs0-busy</c>, <c>bcs0-busy</c>, <c>vcs0-busy</c>,
/// <c>vcs1-busy</c>, <c>vecs0-busy</c>, ...), xe its active ticks over all ticks; the helper hands
/// out either as a share of its interval. The engines of one class are summed over their number,
/// as the DRM clients' times are over a class's capacity, and the loads are the same three:
/// "GPU Core" for the busiest class, "GPU Computing" for render and compute, "GPU Media Engine"
/// for video and video enhancement.
/// </para>
/// <para>
/// Unlike the DRM clients' times (<see cref="DrmClientSampler"/>) this counts what every process
/// renders, another user's included, and needs no walk through <c>/proc</c>. An engine whose counter
/// the helper could not open - an xe engine the device does not have - is left out.
/// </para>
/// </remarks>
/// <param name="helper">The helper.</param>
/// <param name="source">The PMU's driver.</param>
/// <param name="address">The GPU's PCI address.</param>
/// <param name="engines">Its busy values: <c>rcs0-busy</c>, ...</param>
internal sealed class HelperEngineLoads(ILinuxTelemetryHelper helper, HelperValueSource source, string address, IReadOnlyList<string> engines)
{
    private readonly HelperValueKey[] _keys = [.. engines.Select(engine => HelperValueKey.Gpu(source, address, engine))];

    /// <summary>The helper behind the loads.</summary>
    public ILinuxTelemetryHelper Helper => helper;

    /// <summary>The loads since the previous read, or <c>null</c> while the helper has none.</summary>
    public DrmEngineLoads? Loads(ReadPass pass) => pass.Once(this, Compute);

    private DrmEngineLoads? Compute(ReadPass pass)
    {
        var classes = new Dictionary<string, (double Sum, int Count)>(StringComparer.Ordinal);

        foreach (var key in _keys)
        {
            if (helper.Read(pass, key) is not { } share)
            {
                continue;
            }

            var engineClass = ClassOf(key.Name);
            var (sum, count) = classes.GetValueOrDefault(engineClass);

            classes[engineClass] = (sum + share, count + 1);
        }

        if (classes.Count == 0)
        {
            return null;
        }

        double? Of(params string[] names) => Numbers.Max(names
            .Where(classes.ContainsKey)
            .Select(name => (double?)Math.Round(classes[name].Sum / classes[name].Count, 1, MidpointRounding.AwayFromZero)));

        return new DrmEngineLoads(
            Of([.. classes.Keys]) ?? 0d,
            Of("rcs", "ccs"),
            Of("vcs", "vecs"));
    }

    /// <summary>"vcs1-busy" belongs to the class "vcs".</summary>
    private static string ClassOf(string engine)
    {
        var end = engine.IndexOf('-');
        var name = end < 0 ? engine : engine[..end];

        return name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
    }
}
