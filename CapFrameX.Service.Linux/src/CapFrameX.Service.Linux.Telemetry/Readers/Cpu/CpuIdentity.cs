using System.Globalization;
using System.Text.RegularExpressions;
using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Telemetry.Readers.Cpu;

/// <summary>
/// Who made the processors and what they are called, from <c>/proc/cpuinfo</c>.
/// </summary>
/// <remarks>
/// On x86 every logical CPU has a block with <c>vendor_id</c>, <c>model name</c> and
/// <c>physical id</c>. Other architectures write other keys; a processor is then "CPU" and its
/// hardware id starts with <c>genericcpu</c>, as the Windows source names a processor it does not
/// know.
/// </remarks>
internal sealed partial class CpuIdentity
{
    /// <summary>The file.</summary>
    public const string Path = "/proc/cpuinfo";

    private readonly Dictionary<int, string> _names;
    private readonly string _fallback;

    private CpuIdentity(string segment, Dictionary<int, string> names, string fallback, int? family = null, int? model = null)
    {
        Segment = segment;
        Family = family;
        Model = model;
        _names = names;
        _fallback = fallback;
    }

    /// <summary>
    /// The first part of the hardware id, by vendor as LibreHardwareMonitor spells it:
    /// <c>intelcpu</c>, <c>amdcpu</c>, <c>genericcpu</c>.
    /// </summary>
    public string Segment { get; }

    /// <summary>The processor's family as the kernel counts it (<c>cpu family</c>, 6 for Intel's Core), or <c>null</c>.</summary>
    public int? Family { get; }

    /// <summary>The processor's model as the kernel counts it, the extended model included (<c>model</c>), or <c>null</c>.</summary>
    public int? Model { get; }

    /// <summary>The name of the processor in a package.</summary>
    public string NameOf(int package) => _names.TryGetValue(package, out var name) ? name : _fallback;

    /// <summary>Reads the file; a file that cannot be read gives a nameless generic processor.</summary>
    public static CpuIdentity Read(ILinuxFileSystem fileSystem)
    {
        var names = new Dictionary<int, string>();
        string? vendor = null;
        string? first = null;
        int? family = null;
        int? cpuModel = null;

        if (fileSystem.ReadText(Path) is { IsOk: true } read)
        {
            string? model = null;
            int? package = null;

            void Close()
            {
                if (model is not null)
                {
                    first ??= model;
                    names.TryAdd(package ?? 0, model);
                }

                model = null;
                package = null;
            }

            foreach (var line in read.Text.AsSpan().EnumerateLines())
            {
                if (line.IsWhiteSpace())
                {
                    Close();

                    continue;
                }

                var colon = line.IndexOf(':');

                if (colon < 0)
                {
                    continue;
                }

                var key = line[..colon].Trim();
                var value = line[(colon + 1)..].Trim();

                if (key.SequenceEqual("vendor_id"))
                {
                    vendor ??= value.ToString();
                }
                else if (key.SequenceEqual("model name"))
                {
                    model = Clean(value.ToString());
                }
                else if (key.SequenceEqual("cpu family")
                    && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var familyNumber))
                {
                    family ??= familyNumber;
                }
                else if (key.SequenceEqual("model")
                    && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var modelNumber))
                {
                    cpuModel ??= modelNumber;
                }
                else if (key.SequenceEqual("physical id")
                    && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                {
                    package = id;
                }
            }

            Close();
        }

        var segment = vendor switch
        {
            "GenuineIntel" => "intelcpu",
            "AuthenticAMD" or "HygonGenuine" => "amdcpu",
            _ => "genericcpu",
        };

        return new CpuIdentity(segment, names, first ?? "CPU", family, cpuModel);
    }

    /// <summary>
    /// A brand string without its decoration: "13th Gen Intel(R) Core(TM) i7-13700H" reads
    /// "13th Gen Intel Core i7-13700H", "AMD Ryzen 7 7800X3D 8-Core Processor" reads
    /// "AMD Ryzen 7 7800X3D", as the Windows source shortens them.
    /// </summary>
    private static string Clean(string brand)
    {
        var name = Decoration().Replace(brand, " ");

        return Spaces().Replace(name, " ").Trim();
    }

    [GeneratedRegex(@"\((?:R|TM)\)|\bCPU\b|@\s*[\d.]+\s*[GM]Hz|\b(?:\d+|Dual|Triple|Quad|Six|Eight)[- ]Core Processor\b|\bProcessor\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Decoration();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}
