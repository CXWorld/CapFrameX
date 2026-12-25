using System.Globalization;
using System.Linq.Expressions;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Data.Session.Converters;
using CapFrameX.Service.Records;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using LegacyRun = CapFrameX.Data.Session.Classes.SessionRun;
using LegacySession = CapFrameX.Data.Session.Classes.Session;
using StoredRun = CapFrameX.Service.Data.Models.SessionRun;
using StoredSession = CapFrameX.Service.Data.Models.Session;

namespace CapFrameX.Service.Application.Records;

/// <summary>
/// How the database holds a capture: puts one in, and rebuilds it.
/// </summary>
/// <remarks>
/// Nothing else knows in which form it lies there. A record that holds its capture has no file to be read, so whoever works with captures gets it from here instead. The result is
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
    public static Expression<Func<StoredRun, bool>> IsHeld { get; } = run => run.CaptureDataJson != null && run.CaptureDataJson != "";

    /// <summary>Puts a capture into a record that has none.</summary>
    /// <param name="record">The record.</param>
    /// <param name="text">The capture as the text of its file, taken apart: what is stored.</param>
    /// <param name="capture">The same as the model reads it, for what the runs are told apart by.</param>
    public static void Hold(StoredSession record, RecordText text, ISession capture)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(capture);

        record.InfoJson = text.Info;

        var runs = capture.Runs ?? [];

        for (var index = 0; index < runs.Count; index++)
        {
            var run = runs[index];
            var payload = index < text.Runs.Count ? text.Runs[index] : null;

            record.Runs.Add(new StoredRun
            {
                Id = Guid.NewGuid(),
                SessionId = record.Id,
                RunIndex = index,
                Hash = run?.Hash,
                CreatedAt = record.CreatedAt,
                PresentMonRuntime = run?.PresentMonRuntime,
                SampleTime = run?.SampleTime ?? 0,
                CaptureDataJson = payload?.CaptureData,
                SensorDataJson = payload?.SensorData,
                RtssFrameTimesJson = payload?.RtssFrameTimes,
                PmdGpuPowerJson = payload?.PmdGpuPower,
                PmdCpuPowerJson = payload?.PmdCpuPower,
                PmdSystemPowerJson = payload?.PmdSystemPower,
            });
        }
    }

    /// <summary>Whether a record carries its capture rather than pointing at one.</summary>
    /// <param name="runs">The record's runs.</param>
    public static bool HasCapture(IEnumerable<StoredRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        return runs.Any(run => !string.IsNullOrEmpty(run.CaptureDataJson));
    }

    /// <summary>Builds the capture a record holds.</summary>
    /// <param name="record">The indexed row.</param>
    /// <param name="runs">Its runs, in the order they were recorded.</param>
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
            var rebuilt = new LegacyRun
            {
                Hash = run.Hash,
                PresentMonRuntime = run.PresentMonRuntime,
                SampleTime = (int)Math.Round(run.SampleTime),
                CaptureData = Part<SessionCaptureData>(run.CaptureDataJson),
                RTSSFrameTimes = Part<float[]>(run.RtssFrameTimesJson),
                PmdGpuPower = Part<float[]>(run.PmdGpuPowerJson),
                PmdCpuPower = Part<float[]>(run.PmdCpuPowerJson),
                PmdSystemPower = Part<float[]>(run.PmdSystemPowerJson),
            };

            if (AreNamedReadings(run.SensorDataJson))
            {
                rebuilt.SensorData2 = Part<SessionSensorData2>(run.SensorDataJson, Sensors);
            }
            else
            {
                rebuilt.SensorData = Part<SessionSensorData>(run.SensorDataJson);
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
    public static string ToFile(StoredSession record, IReadOnlyList<StoredRun> runs)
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
            json.WriteStartObject();
            Value("Hash", run.Hash);
            Value("PresentMonRuntime", run.PresentMonRuntime);
            Value("SampleTime", (int)Math.Round(run.SampleTime));
            Raw("CaptureData", run.CaptureDataJson);
            Raw(AreNamedReadings(run.SensorDataJson) ? "SensorData2" : "SensorData", run.SensorDataJson);
            Raw("RTSSFrameTimes", run.RtssFrameTimesJson);
            Raw("PmdGpuPower", run.PmdGpuPowerJson);
            Raw("PmdCpuPower", run.PmdCpuPowerJson);
            Raw("PmdSystemPower", run.PmdSystemPowerJson);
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
