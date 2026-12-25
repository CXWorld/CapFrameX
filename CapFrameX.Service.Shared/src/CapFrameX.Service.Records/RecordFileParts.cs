using System.Text;
using System.Text.Json;
using CapFrameX.Data.Session.Contracts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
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
    private static readonly JsonReaderOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Reads the payloads out of a capture file's text.</summary>
    /// <remarks>
    /// By going through it once and cutting the parts out. A document of it would be simpler to read here, but takes its memory from the pool every
    /// thread keeps some of: an import of a few hundred captures left hundreds of megabytes there.
    /// </remarks>
    /// <param name="content">The text of a file that <see cref="RecordFileReader"/> took for a capture.</param>
    public static RecordText Read(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        try
        {
            return Cut(Encoding.UTF8.GetBytes(content));
        }
        catch (JsonException)
        {
            // The model's parser takes more than JSON allows, such as a bare NaN. It holds every number as an object, which is why it is
            // not the first choice: a long capture has millions of them.
            var read = JsonConvert.DeserializeObject<JToken>(content, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });

            return Cut(Encoding.UTF8.GetBytes(read?.ToString(Formatting.None) ?? "null"));
        }
    }

    /// <summary>The same parts of a capture that has no file: what <see cref="Read"/> would find in the one 1.x would write.</summary>
    /// <remarks>
    /// Without the way over the text of that file. An hour of a game is seventy megabytes of numbers, and at the end of the session Windows
    /// gives the service five seconds to put them away. So the columns are written side by side, on half of the processor and no more than
    /// four threads: the game may still be running.
    /// </remarks>
    /// <param name="capture">The capture.</param>
    public static RecordText Of(ISession capture)
    {
        ArgumentNullException.ThrowIfNull(capture);

        return new RecordText(
            Text(capture.Info),
            [.. (capture.Runs ?? []).Select(run => new RecordRunParts(
                CaptureData: Columns(run.CaptureData),
                SensorData: Text(run.SensorData2) ?? Text(run.SensorData),
                RtssFrameTimes: Text(run.RTSSFrameTimes),
                PmdGpuPower: Text(run.PmdGpuPower),
                PmdCpuPower: Text(run.PmdCpuPower),
                PmdSystemPower: Text(run.PmdSystemPower)))]);
    }

    private static readonly DefaultContractResolver Contracts = new();

    private static string? Text(object? part) => part is null ? null : JsonConvert.SerializeObject(part);

    private static string? Columns(ISessionCaptureData? data)
    {
        if (data is null)
        {
            return null;
        }

        var columns = ((JsonObjectContract)Contracts.ResolveContract(data.GetType())).Properties.Where(column => !column.Ignored && column.Readable).ToArray();
        var texts = new string[columns.Length];

        Parallel.For(
            0,
            columns.Length,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) },
            index => texts[index] = JsonConvert.SerializeObject(columns[index].ValueProvider!.GetValue(data)));

        return "{" + string.Join(',', columns.Select((column, index) => $"\"{column.PropertyName}\":{texts[index]}")) + "}";
    }

    private static RecordText Cut(byte[] text)
    {
        var reader = new Utf8JsonReader(text, Lenient);
        var runs = new List<RecordRunParts>();
        string? info = null;

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return new RecordText(null, runs);
        }

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString();
            reader.Read();

            if (Is(name, "Info"))
            {
                info = Part(ref reader, text);
            }
            else if (Is(name, "Runs") && reader.TokenType == JsonTokenType.StartArray)
            {
                runs.Clear();

                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    runs.Add(Run(ref reader, text));
                }
            }
            else
            {
                reader.Skip();
            }
        }

        return new RecordText(info, runs);
    }

    private static RecordRunParts Run(ref Utf8JsonReader reader, byte[] text)
    {
        var parts = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                reader.Read();

                if (Kept.Contains(name))
                {
                    parts[name] = Part(ref reader, text);
                }
                else
                {
                    reader.Skip();
                }
            }
        }

        return new RecordRunParts(
            CaptureData: parts.GetValueOrDefault("CaptureData"),
            SensorData: parts.GetValueOrDefault("SensorData2") ?? parts.GetValueOrDefault("SensorData"),
            RtssFrameTimes: parts.GetValueOrDefault("RTSSFrameTimes"),
            PmdGpuPower: parts.GetValueOrDefault("PmdGpuPower"),
            PmdCpuPower: parts.GetValueOrDefault("PmdCpuPower"),
            PmdSystemPower: parts.GetValueOrDefault("PmdSystemPower"));
    }

    // Named in any case, as the model reads them.
    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase)
    {
        "CaptureData", "SensorData2", "SensorData", "RTSSFrameTimes", "PmdGpuPower", "PmdCpuPower", "PmdSystemPower",
    };

    private static bool Is(string? name, string wanted) => string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value the reader is at, letter by letter; the reader is at its end afterwards.</summary>
    private static string? Part(ref Utf8JsonReader reader, byte[] text)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        var start = (int)reader.TokenStartIndex;
        reader.Skip();

        return Encoding.UTF8.GetString(text, start, (int)reader.BytesConsumed - start);
    }
}
