using System.Text.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using JsonException = System.Text.Json.JsonException;

namespace CapFrameX.Service.Records;

/// <summary>One run's payload, exactly as it stood in the capture file.</summary>
/// <param name="CaptureData">Frame arrays.</param>
/// <param name="SensorData">Hardware readings.</param>
/// <param name="RtssFrameTimes">RTSS frame times.</param>
/// <param name="PmdGpuPower">PMD graphics power.</param>
/// <param name="PmdCpuPower">PMD processor power.</param>
/// <param name="PmdSystemPower">PMD system power.</param>
public sealed record RecordRunParts(
    string? CaptureData,
    string? SensorData,
    string? RtssFrameTimes,
    string? PmdGpuPower,
    string? PmdCpuPower,
    string? PmdSystemPower);

/// <summary>A capture file, taken apart into what the database holds of it.</summary>
/// <param name="Info">What the capture recorded about itself and the PC.</param>
/// <param name="Runs">One entry per run, in the order the file lists them.</param>
public sealed record RecordText(string? Info, IReadOnlyList<RecordRunParts> Runs);

/// <summary>
/// The parts of a capture file that are stored rather than interpreted.
/// </summary>
/// <remarks>
/// Taken as raw JSON out of the file rather than serialised back from the parsed model. The 1.x
/// model reads several of these through converters that are lossy in one direction - sensor data
/// most of all - so a round trip through it would quietly store something other than what the user
/// captured. Text in, text out: whatever the file said is what the database holds, and what comes
/// back out parses exactly as the file did.
/// </remarks>
public static class RecordFileParts
{
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Reads the payloads out of a capture file's text.</summary>
    /// <param name="content">The text of a file that <see cref="RecordFileReader"/> took for a capture.</param>
    public static RecordText Read(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        try
        {
            using var document = JsonDocument.Parse(content, Lenient);

            return Read(document.RootElement);
        }
        catch (JsonException)
        {
            // The model's parser takes more than JSON allows, such as a bare NaN. It holds every number as an object, which is why it is
            // not the first choice: a long capture has millions of them.
            var read = JsonConvert.DeserializeObject<JToken>(content, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });

            using var strict = JsonDocument.Parse(read?.ToString(Formatting.None) ?? "null");

            return Read(strict.RootElement);
        }
    }

    private static RecordText Read(JsonElement root)
    {
        var parts = new List<RecordRunParts>();

        if (Property(root, "Runs") is { ValueKind: JsonValueKind.Array } runs)
        {
            foreach (var run in runs.EnumerateArray())
            {
                parts.Add(new RecordRunParts(
                    CaptureData: Text(run, "CaptureData"),
                    SensorData: Text(run, "SensorData2") ?? Text(run, "SensorData"),
                    RtssFrameTimes: Text(run, "RTSSFrameTimes"),
                    PmdGpuPower: Text(run, "PmdGpuPower"),
                    PmdCpuPower: Text(run, "PmdCpuPower"),
                    PmdSystemPower: Text(run, "PmdSystemPower")));
            }
        }

        return new RecordText(Text(root, "Info"), parts);
    }

    private static string? Text(JsonElement parent, string name) =>
        Property(parent, name) is { ValueKind: not JsonValueKind.Null } value ? value.GetRawText() : null;

    /// <summary>As the model finds it: under its name, else under the same in other letters.</summary>
    private static JsonElement? Property(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (parent.TryGetProperty(name, out var value))
        {
            return value;
        }

        foreach (var property in parent.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }
}
