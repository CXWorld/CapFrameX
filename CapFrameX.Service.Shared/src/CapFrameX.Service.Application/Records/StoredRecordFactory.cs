using System.Globalization;
using System.Linq.Expressions;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Data.Session.Converters;
using CapFrameX.Service.Data;
using CapFrameX.Service.Records;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using LegacyRun = CapFrameX.Data.Session.Classes.SessionRun;
using LegacySession = CapFrameX.Data.Session.Classes.Session;
using StoredRun = CapFrameX.Service.Data.Models.SessionRun;
using StoredSession = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Application.Records;

/// <summary>A capture that a record holds is there and cannot be read. The message is for the user.</summary>
/// <param name="message">Which part of it.</param>
/// <param name="inner">What was wrong with it.</param>
public sealed class DamagedCaptureException(string message, Exception inner) : Exception(message, inner);

/// <summary>A capture as the database holds it (<see cref="StoredRecordFactory.Pack"/>), before it is in a record.</summary>
/// <param name="Info">What it says about itself, which is not packed.</param>
/// <param name="Runs">Its runs.</param>
public sealed record PackedCapture(string? Info, IReadOnlyList<StoredRun> Runs);

/// <summary>
/// How the database holds a capture: puts one in, and rebuilds it.
/// </summary>
/// <remarks>
/// Nothing else knows in which form it lies there: its measurements are packed (<see cref="PackedText"/>). A record that holds its capture has no file to be read, so whoever works with captures gets it from here instead. The result is
/// the same model a file produces, with everything in it, which is why the statistics, the sensors, the aggregation and the report
/// need to know nothing about where a record came from.
/// </remarks>
public static class StoredRecordFactory
{
    private static readonly JsonSerializerSettings Sensors = new()
    {
        MissingMemberHandling = RecordFileReader.Settings.MissingMemberHandling,
        NullValueHandling = RecordFileReader.Settings.NullValueHandling,
        Converters = [new SessionSensorData2TypeConverter()],
    };

    private static readonly JsonSerializerSettings AsWritten = new() { DateParseHandling = DateParseHandling.None };

    /// <summary>The same as <see cref="HasCapture"/>, as a question to the database.</summary>
    public static Expression<Func<StoredRun, bool>> IsHeld { get; } = run => run.CaptureData != null && run.CaptureData.Length > 0;

    /// <summary>
    /// About what captures take in the database. Packed, real ones take a little more than a quarter of their files.
    /// </summary>
    /// <param name="bytes">How large their files are.</param>
    public static long SizeInDatabase(long bytes) => bytes / 3;

    /// <summary>Packs a capture for the database. This is the slow part, for which nobody needs the <see cref="RecordGate"/>.</summary>
    /// <param name="text">The capture as the text of its file, taken apart: what is stored.</param>
    /// <param name="capture">The same as the model reads it, for what the runs are told apart by.</param>
    public static PackedCapture Pack(RecordText text, ISession capture)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(capture);

        return new PackedCapture(text.Info, [.. (capture.Runs ?? []).Select((run, index) =>
        {
            var parts = index < text.Runs.Count ? text.Runs[index] : null;

            return new StoredRun
            {
                Id = Guid.NewGuid(),
                RunIndex = index,
                Hash = run?.Hash,
                PresentMonRuntime = run?.PresentMonRuntime,
                SampleTime = run?.SampleTime ?? 0,
                CaptureData = PackedText.Pack(parts?.CaptureData),
                SensorData = PackedText.Pack(parts?.SensorData),
                RtssFrameTimes = PackedText.Pack(parts?.RtssFrameTimes),
                PmdGpuPower = PackedText.Pack(parts?.PmdGpuPower),
                PmdCpuPower = PackedText.Pack(parts?.PmdCpuPower),
                PmdSystemPower = PackedText.Pack(parts?.PmdSystemPower),
            };
        })]);
    }

    /// <summary>Puts a capture into a record that has none.</summary>
    /// <param name="record">The record.</param>
    /// <param name="capture">The capture; into one record only.</param>
    public static void Hold(StoredSession record, PackedCapture capture)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(capture);

        record.InfoJson = capture.Info;

        foreach (var run in capture.Runs)
        {
            run.SessionId = record.Id;
            run.CreatedAt = record.CreatedAt;
            record.Runs.Add(run);
        }
    }

    /// <summary>Whether a record carries its capture rather than pointing at one.</summary>
    /// <param name="runs">The record's runs.</param>
    public static bool HasCapture(IEnumerable<StoredRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        return runs.Any(run => run.CaptureData is { Length: > 0 });
    }

    /// <summary>Builds the capture a record holds.</summary>
    /// <param name="record">The indexed row.</param>
    /// <param name="runs">Its runs, in the order they were recorded.</param>
    /// <exception cref="DamagedCaptureException">A part of it cannot be unpacked.</exception>
    public static ISession Rebuild(StoredSession record, IReadOnlyList<StoredRun> runs)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(runs);

        var session = new LegacySession
        {
            Hash = record.Hash,
            Info = Info(record),
            Runs = new List<ISessionRun>(runs.Count),
        };

        foreach (var run in runs)
        {
            var parts = Unpack(run);
            var rebuilt = new LegacyRun
            {
                Hash = run.Hash,
                PresentMonRuntime = run.PresentMonRuntime,
                SampleTime = (int)Math.Round(run.SampleTime),
                CaptureData = Part<SessionCaptureData>(parts.CaptureData),
                RTSSFrameTimes = Part<float[]>(parts.RtssFrameTimes),
                PmdGpuPower = Part<float[]>(parts.PmdGpuPower),
                PmdCpuPower = Part<float[]>(parts.PmdCpuPower),
                PmdSystemPower = Part<float[]>(parts.PmdSystemPower),
            };

            if (AreNamedReadings(parts.SensorData))
            {
                rebuilt.SensorData2 = Part<SessionSensorData2>(parts.SensorData, Sensors);
            }
            else
            {
                rebuilt.SensorData = Part<SessionSensorData>(parts.SensorData);
            }

            session.Runs.Add(rebuilt);
        }

        return session;
    }

    /// <summary>
    /// Writes the capture a record holds as a capture file, with every part as it was taken in and the user's corrections.
    /// </summary>
    /// <param name="record">The indexed row.</param>
    /// <param name="runs">Its runs, in the order they were recorded.</param>
    /// <param name="withoutDamaged">Leaves out a part that cannot be unpacked, for a capture nobody will have but in this file.</param>
    /// <exception cref="DamagedCaptureException">A part of it cannot be unpacked.</exception>
    public static string ToFile(StoredSession record, IReadOnlyList<StoredRun> runs, bool withoutDamaged = false)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(runs);

        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using var json = new JsonTextWriter(text);

        json.WriteStartObject();
        Value("Hash", record.Hash);
        Raw("Info", CorrectedInfo(record));
        json.WritePropertyName("Runs");
        json.WriteStartArray();

        foreach (var run in runs)
        {
            var parts = Unpack(run, withoutDamaged);

            json.WriteStartObject();
            Value("Hash", run.Hash);
            Value("PresentMonRuntime", run.PresentMonRuntime);
            Value("SampleTime", (int)Math.Round(run.SampleTime));
            Raw("CaptureData", parts.CaptureData);
            Raw(AreNamedReadings(parts.SensorData) ? "SensorData2" : "SensorData", parts.SensorData);
            Raw("RTSSFrameTimes", parts.RtssFrameTimes);
            Raw("PmdGpuPower", parts.PmdGpuPower);
            Raw("PmdCpuPower", parts.PmdCpuPower);
            Raw("PmdSystemPower", parts.PmdSystemPower);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();

        return text.ToString();

        void Value(string name, object? value)
        {
            json.WritePropertyName(name);
            json.WriteValue(value);
        }

        void Raw(string name, string? part)
        {
            json.WritePropertyName(name);
            json.WriteRawValue(string.IsNullOrEmpty(part) ? "null" : part);
        }
    }

    /// <summary>
    /// The machine: what the capture said, with what the user may correct out of the row.
    /// </summary>
    /// <remarks>
    /// A correction is written to the row. Reading those fields back out of the capture would show the imported original and quietly
    /// undo the edit in every view that goes through the parsed model.
    /// </remarks>
    private static SessionInfo Info(StoredSession record)
    {
        if (Part<SessionInfo>(record.InfoJson) is not { } info)
        {
            return FromTheRowAlone(record);
        }

        info.GameName = Corrected(info.GameName, record.GameName);
        info.Comment = Corrected(info.Comment, record.Comment);
        info.Processor = Corrected(info.Processor, record.Processor);
        info.GPU = Corrected(info.GPU, record.Gpu);
        info.SystemRam = Corrected(info.SystemRam, record.SystemRam);
        info.Motherboard = Corrected(info.Motherboard, record.Motherboard);
        info.ResolutionInfo = Corrected(info.ResolutionInfo, record.ResolutionInfo);

        return info;
    }

    /// <summary>The same as text, for a file.</summary>
    private static string CorrectedInfo(StoredSession record)
    {
        if (string.IsNullOrEmpty(record.InfoJson) || JsonConvert.DeserializeObject<JObject>(record.InfoJson, AsWritten) is not { } info)
        {
            return JsonConvert.SerializeObject(FromTheRowAlone(record), RecordFileReader.Settings);
        }

        Set(nameof(SessionInfo.GameName), record.GameName);
        Set(nameof(SessionInfo.Comment), record.Comment);
        Set(nameof(SessionInfo.Processor), record.Processor);
        Set(nameof(SessionInfo.GPU), record.Gpu);
        Set(nameof(SessionInfo.SystemRam), record.SystemRam);
        Set(nameof(SessionInfo.Motherboard), record.Motherboard);
        Set(nameof(SessionInfo.ResolutionInfo), record.ResolutionInfo);

        return info.ToString(Formatting.None);

        void Set(string name, string? corrected)
        {
            var property = info.Property(name, StringComparison.OrdinalIgnoreCase);
            var said = (string?)property?.Value;
            var value = Corrected(said, corrected);

            if (!string.Equals(said, value, StringComparison.Ordinal))
            {
                info[property?.Name ?? name] = value;
            }
        }
    }

    /// <summary>What the row says, but for the kinds of nothing: a row without a comment does not make one of an empty one.</summary>
    private static string? Corrected(string? said, string? row) =>
        string.IsNullOrWhiteSpace(said) && string.IsNullOrWhiteSpace(row) ? said : row;

    /// <summary>For a record that was imported before the row kept what the capture said about itself.</summary>
    private static SessionInfo FromTheRowAlone(StoredSession record) =>
        new()
        {
            GameName = record.GameName,
            ProcessName = record.ProcessName,
            Comment = record.Comment,
            Processor = record.Processor,
            Motherboard = record.Motherboard,
            SystemRam = record.SystemRam,
            GPU = record.Gpu,
            GPUCount = record.GpuCount?.ToString(CultureInfo.InvariantCulture),
            GpuCoreClock = record.GpuCoreClock?.ToString(CultureInfo.InvariantCulture),
            GpuMemoryClock = record.GpuMemoryClock?.ToString(CultureInfo.InvariantCulture),
            BaseDriverVersion = record.BaseDriverVersion,
            DriverPackage = record.DriverPackage,
            GPUDriverVersion = record.GpuDriverVersion,
            OS = record.Os,
            ApiInfo = record.ApiInfo,
            ResizableBar = Switch(record.ResizableBar),
            WinGameMode = Switch(record.WinGameMode),
            HAGS = Switch(record.Hags),
            PresentationMode = record.PresentationMode,
            ResolutionInfo = record.ResolutionInfo,
            CreationDate = record.CreatedAt,
        };

    /// <summary>The parts of a run as the text they were in the capture file.</summary>
    private static RecordRunParts Unpack(StoredRun run, bool withoutDamaged = false)
    {
        return new RecordRunParts(
            Text(run.CaptureData, "frames"),
            Text(run.SensorData, "sensor readings"),
            Text(run.RtssFrameTimes, "RTSS frame times"),
            Text(run.PmdGpuPower, "power readings"),
            Text(run.PmdCpuPower, "power readings"),
            Text(run.PmdSystemPower, "power readings"));

        string? Text(byte[]? part, string what)
        {
            try
            {
                return PackedText.Unpack(part);
            }
            catch (InvalidDataException) when (withoutDamaged)
            {
                return null;
            }
            catch (InvalidDataException exception)
            {
                throw new DamagedCaptureException($"The capture is damaged in the database: the {what} of run {run.RunIndex + 1} cannot be read.", exception);
            }
        }
    }

    private static T? Part<T>(string? json, JsonSerializerSettings? settings = null)
        where T : class
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonConvert.DeserializeObject<T>(json, settings ?? RecordFileReader.Settings);
        }
        catch (JsonException)
        {
            // A run whose payload will not parse contributes nothing, the way a run without frame
            // data does. Failing the whole record would lose the runs that are fine.
            return null;
        }
    }

    /// <summary>
    /// Which of the two forms of sensor data a text is. Today's names every reading and has an object for each; the one before it
    /// had a list for each.
    /// </summary>
    private static bool AreNamedReadings(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return true;
        }

        using var reader = new JsonTextReader(new StringReader(json));

        while (reader.Read())
        {
            if (reader.Depth == 1 && reader.TokenType is JsonToken.StartObject or JsonToken.StartArray)
            {
                return reader.TokenType == JsonToken.StartObject;
            }
        }

        return true;
    }

    /// <summary>Back into the three-state wording the capture format uses.</summary>
    private static string? Switch(bool? value) => value switch
    {
        true => "Enabled",
        false => "Disabled",
        null => null,
    };
}
