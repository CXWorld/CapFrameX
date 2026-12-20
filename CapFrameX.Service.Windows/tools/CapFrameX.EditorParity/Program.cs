using System.IO;
using System.Windows;
using CapFrameX.OSD.Controls;

namespace CapFrameX.EditorParity;

/// <summary>
/// Does the same in the window of CapFrameX 1.x's designer and in an editing session of the service, and compares the
/// designs after every step, byte for byte.
/// </summary>
internal static class Program
{
    private const string Usage = """
        EditorParity <folder> [gestures|fields|adding|containers|groups|charts|design|cores|import|all] [steps]

          folder   designs (*.json), for example overlay-templates
          what     moving and resizing, the fields of the inspector, the palette, several tiles with containers and
                   other designs, groups of readings, charts and run histories, the design as a whole, the groups of
                   cores of designs shown on other PCs, handing designs to another PC, or all of them (default)
          steps    how often in each design (default 8 gestures, 25 fields, 12 additions, 12 containers, 25 groups,
                   60 charts, 20 design)

        The steps are the same in every run. Exit code 0: no difference.
        """;

    [STAThread]
    private static int Main(string[] arguments)
    {
        if (arguments.Length is 0 or > 3 || !Directory.Exists(arguments[0]))
        {
            Console.Error.WriteLine(Usage);

            return 2;
        }

        // The window's styles need one.
        _ = new Application();

        var sources = Readings.OfThisPc();
        var what = arguments.Length > 1 ? arguments[1] : "all";
        var steps = arguments.Length > 2 ? int.Parse(arguments[2]) : 0;

        (string Name, Comparison Comparison, int Steps)[] comparisons =
        [
            ("gestures", new Gestures(), 8),
            ("fields", new Fields(), 25),
            ("adding", new Adding(sources), 12),
            ("containers", new Containers(arguments[0], sources), 12),
            ("groups", new Groups(), 25),
            ("charts", new Charts(), 60),
            ("design", new Design(), 20),
        ];

        var chosen = comparisons.Where(comparison => what == "all" || comparison.Name == what).ToArray();

        var cores = what is "all" or "cores";
        var imports = what is "all" or "import";

        if (chosen.Length == 0 && !cores && !imports)
        {
            Console.Error.WriteLine(Usage);

            return 2;
        }

        var different = chosen.Count(comparison => !Compare(comparison.Name, comparison.Comparison, arguments[0], steps > 0 ? steps : comparison.Steps, sources));

        return different > 0 || cores && !Cores.Compare(arguments[0]) || imports && !Imports.Compare(arguments[0]) ? 1 : 0;
    }

    private static bool Compare(string name, Comparison comparison, string folder, int steps, IReadOnlyList<OsdTelemetrySource> sources)
    {
        var done = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var refused = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var designs = 0;

        foreach (var (design, json) in Designs())
        {
            DesignerWindow window;

            try
            {
                window = new DesignerWindow(json, sources);
            }
            catch (FormatException)
            {
                // Not every file of such a folder is a design.
                continue;
            }

            if (!window.Document.IsCanvas && !comparison.TakesFlowDesigns)
            {
                Console.WriteLine($"{name}: {design} arranges its tiles itself and is left out.");
                continue;
            }

            var service = new ServiceSession(json, sources, window.Groups);
            var random = new Random(design.Sum(letter => letter));

            designs++;

            for (var step = 0; step < steps; step++)
            {
                var levels = window.Levels();
                var level = levels[random.Next(levels.Count)];

                window.Enter(level);

                var path = string.Join('/', level);
                var (what, refusal, difference) = comparison.Next(random, window, service, path);

                if (what is null)
                {
                    continue;
                }

                // The renderer draws no gauge below 16 pixels. The window leaves it in its document and says so; the
                // service takes the step back.
                if (difference is null && refusal?.Contains("too small for a gauge", StringComparison.Ordinal) == true && !DesignerWindow.Draws(window.Json))
                {
                    window.Replace(service.Json);
                }

                if ((difference ?? DifferenceOf(window.Json, service.Json)) is { } found)
                {
                    Console.WriteLine($"{name}: {design}, step {step}, {what} in '{path}': {found}\nThe window says: {window.Status}\nThe service says: {refusal ?? "done"}");

                    return false;
                }

                Count(done, what);

                if (refusal is not null)
                {
                    Count(refused, refusal);
                }
            }
        }

        Console.WriteLine($"{name}: {done.Values.Sum()} steps in {designs} designs, {refused.Values.Sum()} refused by both: no difference");
        Console.WriteLine($"  {string.Join(", ", done.Select(entry => $"{entry.Key} {entry.Value}"))}");

        foreach (var (reason, times) in refused.OrderByDescending(entry => entry.Value).Take(8))
        {
            Console.WriteLine($"  {times} x {reason}");
        }

        return designs > 0;

        // No shipped design arranges its tiles itself any more, but those of the gallery begin that way.
        IEnumerable<(string Name, string Json)> Designs() => Directory.GetFiles(folder, "*.json")
            .Order(StringComparer.Ordinal)
            .Select(file => (Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)))
            .Concat(comparison.TakesFlowDesigns
                ? OsdDesignPresets.All.Select(preset => (preset.Id, Document: preset.CreateDocument())).Where(preset => !preset.Document.IsCanvas).Select(preset => (preset.Id, preset.Document.ToJson()))
                : []);

        static void Count(SortedDictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
    }

    /// <summary>Where two designs part, with what is around; <c>null</c> when they do not.</summary>
    private static string? DifferenceOf(string window, string service)
    {
        if (window == service)
        {
            return null;
        }

        var at = window.Zip(service).TakeWhile(pair => pair.First == pair.Second).Count();

        return $"the designs part at {at}\n{Around(window)}\n--- in the service\n{Around(service)}";

        string Around(string json) => json[Math.Max(0, at - 160)..Math.Min(json.Length, at + 120)];
    }
}

/// <summary>The same readings for both: those the window shows without a PC, and a hybrid processor's cores.</summary>
internal static class Readings
{
    public static IReadOnlyList<OsdTelemetrySource> OfThisPc()
    {
        var demo = (IEnumerable<OsdTelemetrySource>)typeof(OsdEditorControl)
            .GetMethod("DemoSources", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, null)!;

        // The run history reads a source of its own, which the service adds itself.
        return
        [
            .. demo.Where(source => source.Key != "runHistoryTable" && string.IsNullOrEmpty(source.GroupKey)),
            .. Cores("loads", "Core loads", "%", performance: 6, efficient: 6),
            .. Cores("clocks", "Core clocks", "MHz", performance: 3, efficient: 0),
            .. Cores("temperatures", "Core temperatures", "°C", performance: 2, efficient: 2),
        ];
    }

    private static IEnumerable<OsdTelemetrySource> Cores(string family, string name, string unit, int performance, int efficient)
    {
        for (var core = 1; core <= performance + efficient; core++)
        {
            // An E-core has one thread and is named without it. A processor of one sort names none.
            var type = efficient == 0 ? null : core > performance ? "E" : "P";

            for (var thread = 1; thread <= (type == "E" ? 1 : 2); thread++)
            {
                yield return new OsdTelemetrySource
                {
                    Key = $"core/{family}/{core}/{thread}",
                    Name = $"Core #{core}{(type is null ? string.Empty : $" {type}")}{(type == "E" ? string.Empty : $" Thread #{thread}")}",
                    Unit = unit,
                    Category = "Processor",
                    DeviceKey = "cpu",
                    DeviceName = "CPU",
                    GroupKey = family,
                    GroupName = name,
                    GroupOrder = (core * 1024) + thread,
                    CoreType = type,
                    CoreIndex = core,
                    ThreadIndex = type == "E" ? null : thread,
                };
            }
        }
    }
}
