using System.Globalization;
using CapFrameX.Service.Linux.Telemetry.Sensors;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Gpu;

/// <summary>How busy a graphics card's engines were between two reads, in percent.</summary>
/// <param name="Core">The busiest class of engines: the card's load.</param>
/// <param name="Computing">The engines that render and compute, or <c>null</c> where the card has none.</param>
/// <param name="Media">The engines that decode, encode and process video, or <c>null</c>.</param>
internal sealed record DrmEngineLoads(double Core, double? Computing, double? Media);

/// <summary>
/// The load of a graphics card from what its clients used: the engine times the kernel reports
/// for every open DRM file under <c>/proc/&lt;pid&gt;/fdinfo</c>.
/// </summary>
/// <remarks>
/// <para>
/// Intel's drivers have no file that says how busy the GPU is. They account the time each client
/// - each open file of the card - spent on each class of engines, and show it in the file's
/// <c>fdinfo</c> (Documentation/gpu/drm-usage-stats.rst): <c>i915</c> as nanoseconds
/// (<c>drm-engine-render: 450367774740 ns</c>), <c>xe</c> as cycles of the GPU's clock beside the
/// cycles that passed (<c>drm-cycles-rcs</c>, <c>drm-total-cycles-rcs</c>). A class with several
/// engines says how many (<c>drm-engine-capacity-video: 2</c>). The load of a class is what all
/// clients used of it between two reads, over the time or the cycles that passed and over its
/// capacity. <c>intel_gpu_top</c> shows its per-client figures from the same files.
/// </para>
/// <para>
/// <b>Whose clients.</b> A process shows its files only to its own user and to root, so this is
/// the load the user's processes cause: the compositor of the session, every application, the
/// game. What another user's processes render - a display manager in the background - is not in
/// it. The engines' own counters, which have no such gap, are performance counters that need a
/// capability the service does not have.
/// </para>
/// <para>
/// <b>Cost.</b> Which files are DRM files is found by reading where each open file of each
/// process points, which on the machine this was measured on is 2500 links in 70 processes. So
/// that is done at most every five seconds, and then only the files a process opened since are
/// looked at; every thirty seconds everything is looked at again. A look took 11 ms there. In
/// between a read reads one file per client - 13 on that machine, where the desktop's 38 DRM
/// files belong to that many clients of the Intel GPU - which took 0.9 ms, and that at most twice
/// a second. A process that opens a card is counted from the next look on.
/// </para>
/// <para>
/// Only the <c>i915</c> form was read on a real machine (UHD 770, kernel 7.2); the <c>xe</c> form
/// is the kernel's documentation as remembered.
/// </para>
/// </remarks>
internal sealed class DrmClientSampler
{
    private const string Processes = "/proc";
    private const string DeviceDirectory = "/dev/dri/";

    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LookAgainAtAll = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The loads are taken at most twice a second and stand in between: asked four times a
    /// second, every other read reads the clients' files. A little under half a second, so a read
    /// that comes a few milliseconds early still counts.
    /// </summary>
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(450);

    private static readonly IReadOnlyDictionary<string, DrmEngineLoads> None = new Dictionary<string, DrmEngineLoads>();

    // The service's own process renders nothing, and its open files change with every look.
    private static readonly string Self = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);

    private readonly Dictionary<string, ProcessFiles> _processes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _passedOver = new(StringComparer.Ordinal);

    private bool _looked;
    private long _lookedAt;
    private long _lookedAtAllAt;
    private Dictionary<CounterKey, ulong>? _previous;
    private long _previousAt;
    private IReadOnlyDictionary<string, DrmEngineLoads> _loads = None;

    /// <summary>
    /// The loads of the card at a PCI address since the previous read, or <c>null</c> when there
    /// is no previous read to compare with or the card has no client that reports engine times.
    /// </summary>
    public DrmEngineLoads? Loads(ReadPass pass, string address) =>
        pass.Once(this, Sample).TryGetValue(address, out var loads) ? loads : null;

    private IReadOnlyDictionary<string, DrmEngineLoads> Sample(ReadPass pass)
    {
        var now = pass.Timestamp();

        if (!_looked || pass.Elapsed(_lookedAt, now) >= LookInterval)
        {
            Look(pass, now);
        }

        if (_previous is not null && pass.Elapsed(_previousAt, now) < SampleInterval)
        {
            return _loads;
        }

        var counters = new Dictionary<CounterKey, ulong>();
        var capacities = new Dictionary<(string Card, string Engine), int>();
        var asked = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (process, files) in _processes)
        {
            for (var index = files.Drm.Count - 1; index >= 0; index--)
            {
                var file = files.Drm[index];

                // One client is open through several files, in several processes, and they all
                // show the same counters: one of them is read.
                if (file.Client is { } known && asked.Contains(known))
                {
                    continue;
                }

                if (pass.Text($"{Processes}/{process}/fdinfo/{file.Name}") is { } text
                    && Parse(text, counters, capacities) is { } client)
                {
                    file.Client = client;
                    asked.Add(client);
                }
                else
                {
                    // Closed since the last look, or the file of a driver that reports nothing:
                    // NVIDIA's.
                    files.Drm.RemoveAt(index);
                }
            }
        }

        var previous = _previous;
        var elapsed = previous is null ? TimeSpan.Zero : pass.Elapsed(_previousAt, now);

        _previous = counters;
        _previousAt = now;
        _loads = previous is null ? None : Compute(previous, counters, capacities, elapsed);

        return _loads;
    }

    private static IReadOnlyDictionary<string, DrmEngineLoads> Compute(
        Dictionary<CounterKey, ulong> previous,
        Dictionary<CounterKey, ulong> current,
        Dictionary<(string Card, string Engine), int> capacities,
        TimeSpan elapsed)
    {
        // What every client used of an engine class, and for the cycle counters what was there to use.
        var used = new Dictionary<(string Card, string Engine, CounterKind Kind), double>();

        foreach (var (key, value) in current)
        {
            // A client that is new has nothing to be the difference to; a counter that went back
            // belongs to another client that got the same number.
            var difference = previous.TryGetValue(key, out var before) && value >= before ? value - before : 0d;
            var total = (key.Card, key.Engine, key.Kind);

            used[total] = key.Kind == CounterKind.CyclesAvailable
                ? Math.Max(used.GetValueOrDefault(total), difference)
                : used.GetValueOrDefault(total) + difference;
        }

        var loads = new Dictionary<string, DrmEngineLoads>(StringComparer.Ordinal);

        foreach (var card in used.Keys.Select(key => key.Card).Distinct(StringComparer.Ordinal))
        {
            double? core = null;
            double? computing = null;
            double? media = null;

            foreach (var engine in used.Keys.Where(key => key.Card == card).Select(key => key.Engine).Distinct(StringComparer.Ordinal))
            {
                var capacity = Math.Max(1, capacities.GetValueOrDefault((card, engine), 1));
                double? share = null;

                if (used.TryGetValue((card, engine, CounterKind.Nanoseconds), out var nanoseconds) && elapsed > TimeSpan.Zero)
                {
                    share = nanoseconds / elapsed.TotalNanoseconds / capacity;
                }
                else if (used.TryGetValue((card, engine, CounterKind.Cycles), out var cycles)
                    && used.TryGetValue((card, engine, CounterKind.CyclesAvailable), out var available)
                    && available > 0)
                {
                    share = cycles / available / capacity;
                }

                if (share is not { } busy)
                {
                    continue;
                }

                var percent = Math.Round(Math.Clamp(busy * 100d, 0d, 100d), 1, MidpointRounding.AwayFromZero);

                core = Math.Max(core ?? 0d, percent);

                switch (engine)
                {
                    case "render" or "rcs" or "compute" or "ccs":
                        computing = Math.Max(computing ?? 0d, percent);
                        break;
                    case "video" or "vcs" or "video-enhance" or "vecs":
                        media = Math.Max(media ?? 0d, percent);
                        break;
                }
            }

            if (core is { } load)
            {
                loads[card] = new DrmEngineLoads(load, computing, media);
            }
        }

        return loads;
    }

    /// <summary>Finds the DRM files of the processes whose list of open files changed.</summary>
    private void Look(ReadPass pass, long now)
    {
        var everything = !_looked || pass.Elapsed(_lookedAtAllAt, now) >= LookAgainAtAll;

        if (everything)
        {
            _passedOver.Clear();
            _lookedAtAllAt = now;
        }

        _looked = true;
        _lookedAt = now;

        var running = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in pass.List(Processes))
        {
            if (entry.Length == 0 || !char.IsAsciiDigit(entry[0]) || entry == Self)
            {
                continue;
            }

            running.Add(entry);

            // Another user's process, whose files cannot be listed; not asked again before
            // everything is looked at anew.
            if (_passedOver.Contains(entry))
            {
                continue;
            }

            // The numbers of its open files, from the directory that describes them, whose
            // entries are plain files; those of "fd" beside it are links. Listing the 70
            // directories is what a look costs: it took as long with either.
            var open = pass.List($"{Processes}/{entry}/fdinfo");

            if (open.Count == 0)
            {
                _passedOver.Add(entry);
                _processes.Remove(entry);
                continue;
            }

            var signature = Signature(open);
            var known = everything ? null : _processes.GetValueOrDefault(entry);

            if (known is not null && known.Signature == signature)
            {
                continue;
            }

            // Only where the files that are new point is read: a process that opens and closes
            // files all the time would otherwise have all of them looked at with every look.
            var drm = new List<DrmFile>();
            var seen = new HashSet<string>(open.Count, StringComparer.Ordinal);

            foreach (var file in open)
            {
                seen.Add(file);

                if (known is not null && known.Open.Contains(file))
                {
                    if (known.Drm.Find(candidate => candidate.Name == file) is { } kept)
                    {
                        drm.Add(kept);
                    }
                }
                else if (pass.Link($"{Processes}/{entry}/fd/{file}")?.StartsWith(DeviceDirectory, StringComparison.Ordinal) == true)
                {
                    drm.Add(new DrmFile(file));
                }
            }

            _processes[entry] = new ProcessFiles(signature, seen, drm);
        }

        foreach (var gone in _processes.Keys.Where(process => !running.Contains(process)).ToArray())
        {
            _processes.Remove(gone);
        }

        _passedOver.IntersectWith(running);
    }

    // The numbers of the open files, whatever their order: a process that opened or closed one
    // has another signature. One that closed a file and opened another under the same number does
    // not, which the look at everything catches.
    private static long Signature(IReadOnlyList<string> open)
    {
        // A sum, because the order a directory is listed in is not promised.
        long sum = 0;

        foreach (var file in open)
        {
            if (int.TryParse(file, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                sum = unchecked(sum + ((long)number * number) + number);
            }
        }

        return unchecked((open.Count * 1_000_003L) + sum);
    }

    /// <returns>The client the file belongs to, or <c>null</c> for a file that names none.</returns>
    private static string? Parse(string text, Dictionary<CounterKey, ulong> counters, Dictionary<(string Card, string Engine), int> capacities)
    {
        string? card = null;
        string? client = null;
        List<(string Engine, CounterKind Kind, ulong Value)>? found = null;
        List<(string Engine, int Capacity)>? sizes = null;

        foreach (var line in text.AsSpan().EnumerateLines())
        {
            var colon = line.IndexOf(':');

            if (colon <= 0 || !line.StartsWith("drm-", StringComparison.Ordinal))
            {
                continue;
            }

            var key = line[..colon];
            var value = line[(colon + 1)..].Trim();

            if (key.SequenceEqual("drm-pdev"))
            {
                card = value.ToString();
            }
            else if (key.SequenceEqual("drm-client-id"))
            {
                client = value.ToString();
            }
            else if (key.StartsWith("drm-engine-capacity-", StringComparison.Ordinal))
            {
                if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var capacity))
                {
                    (sizes ??= []).Add((key["drm-engine-capacity-".Length..].ToString(), capacity));
                }
            }
            else if (key.StartsWith("drm-engine-", StringComparison.Ordinal))
            {
                Add(key["drm-engine-".Length..], CounterKind.Nanoseconds, value);
            }
            else if (key.StartsWith("drm-total-cycles-", StringComparison.Ordinal))
            {
                Add(key["drm-total-cycles-".Length..], CounterKind.CyclesAvailable, value);
            }
            else if (key.StartsWith("drm-cycles-", StringComparison.Ordinal))
            {
                Add(key["drm-cycles-".Length..], CounterKind.Cycles, value);
            }
        }

        if (card is null || client is null)
        {
            return null;
        }

        foreach (var (engine, kind, value) in found ?? [])
        {
            // A client read through two of its files all the same counts once.
            var key = new CounterKey(card, client, engine, kind);

            counters[key] = Math.Max(counters.GetValueOrDefault(key), value);
        }

        foreach (var (engine, capacity) in sizes ?? [])
        {
            capacities[(card, engine)] = capacity;
        }

        return $"{card}|{client}";

        void Add(ReadOnlySpan<char> engine, CounterKind kind, ReadOnlySpan<char> value)
        {
            // "450367774740 ns": the number ends at the first space.
            var space = value.IndexOf(' ');

            if (ulong.TryParse(space < 0 ? value : value[..space], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                (found ??= []).Add((engine.ToString(), kind, number));
            }
        }
    }

    private enum CounterKind
    {
        Nanoseconds,
        Cycles,
        CyclesAvailable,
    }

    private readonly record struct CounterKey(string Card, string Client, string Engine, CounterKind Kind);

    private sealed record ProcessFiles(long Signature, HashSet<string> Open, List<DrmFile> Drm);

    /// <summary>An open file of a graphics card: its number, and the client it turned out to belong to.</summary>
    private sealed class DrmFile(string name)
    {
        public string Name { get; } = name;

        public string? Client { get; set; }
    }
}
