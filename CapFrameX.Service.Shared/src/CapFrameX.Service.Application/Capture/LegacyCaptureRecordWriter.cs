using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Records;
using CapFrameX.Statistics.NetStandard;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;

namespace CapFrameX.Service.Application.Capture;

/// <summary>
/// Makes a CapFrameX record of a finished capture: the JSON format of 1.x, and its file where one is wanted.
/// </summary>
/// <remarks>
/// A capture goes into the database (<see cref="CaptureRecorder"/>), in this format. As a file it is written into the capture folder only
/// where the database does not take it, and elsewhere by an export.
/// <list type="bullet">
/// <item>The model is 1.x's own (<c>CapFrameX.Data.Session</c>) and the writer the one that saves
/// edits (<see cref="RecordFileWriter"/>), so 1.9.x opens a 2.0 capture as one of its own, and the
/// library lists it as soon as the file is there.</item>
/// <item>The name is 1.x's: <c>CapFrameX-&lt;process&gt;.exe-&lt;yyyy-MM-ddTHHmmss&gt;.json</c>, local time.
/// Two captures within one second do not overwrite each other, as 1.x's did.</item>
/// <item>The process is named as its platform names programs (<see cref="IPlatformInfo.ExecutableExtension"/>):
/// <c>game.exe</c> on Windows, as in every 1.x record; on Linux a native game keeps its bare name
/// and a game running through Proton the <c>.exe</c> it was reported with.</item>
/// <item>Several runs - an aggregated history - are copied and their start times chained by their
/// frame times, as 1.x's <c>NormalizeStartTimesOfSessionRuns</c> does, so the record reads as one
/// timeline; sensor data is kept only where every run has some, its measure times chained the same
/// way.</item>
/// <item>What describes the PC comes with the capture (<see cref="CaptureRecordRequest.Machine"/>), in the fields and the words of
/// 1.x. What nobody could say is left out rather than guessed. Runs taken from saved records bring theirs
/// (<see cref="CaptureRecordRequest.System"/>), which 1.x copies from the first one.</item>
/// </list>
/// </remarks>
public sealed class LegacyCaptureRecordWriter
{
    private readonly RecordIndexOptions _index;
    private readonly RecordFileWriter _files;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly string _executableExtension;

    /// <summary>Creates the writer.</summary>
    /// <param name="index">Where the capture folder is, and the indexer to tell.</param>
    /// <param name="files">The file writer the record library saves edits with.</param>
    /// <param name="time">The clock of the file name and the creation date.</param>
    /// <param name="logger">Records what was written.</param>
    /// <param name="platform">Says which extension the platform's programs carry; none without it.</param>
    public LegacyCaptureRecordWriter(
        RecordIndexOptions index,
        RecordFileWriter files,
        TimeProvider? time = null,
        ILogger<LegacyCaptureRecordWriter>? logger = null,
        IPlatformInfo? platform = null)
    {
        _index = index ?? throw new ArgumentNullException(nameof(index));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<LegacyCaptureRecordWriter>.Instance;
        _executableExtension = platform?.ExecutableExtension ?? string.Empty;
    }

    /// <summary>The file name 1.x gives a capture.</summary>
    /// <param name="processName">The executable, with or without its extension.</param>
    /// <param name="localTime">When, in local time.</param>
    /// <param name="executableExtension">The extension the platform's programs carry, or empty.</param>
    public static string FileName(string processName, DateTime localTime, string executableExtension = "")
    {
        var name = processName.Contains('?', StringComparison.Ordinal) ? string.Empty : processName;

        // A program's name has none of these. But the name of an aggregate comes out of a capture file, which anybody may have written:
        // "..\..\x" there would be a way out of the capture folder.
        name = WithoutPath(name);

        return $"CapFrameX-{ExecutableName(name, executableExtension)}-{localTime.ToString("yyyy-MM-dd'T'HHmmss", CultureInfo.InvariantCulture)}.json";
    }

    /// <summary>The name for the file of a record: that of the file it came from, or a word about it.</summary>
    /// <param name="origin">The path of that file, or the word. It comes out of the database, which the user's programs can write.</param>
    public static string FileNameOf(string origin)
    {
        ArgumentNullException.ThrowIfNull(origin);

        var name = WithoutPath(origin[(origin.LastIndexOfAny(['/', '\\']) + 1)..]).Trim().TrimEnd('.');

        name = name.EndsWith(RecordFileReader.Extension, StringComparison.OrdinalIgnoreCase) ? name[..^RecordFileReader.Extension.Length] : name;

        return (name.Trim(' ', '.').Length == 0 ? "Capture" : name) + RecordFileReader.Extension;
    }

    private static string WithoutPath(string name) =>
        string.Concat(name.Select(letter => NotInAName.Contains(letter) || char.IsControl(letter) ? '_' : letter));

    // What Windows does not take in a file name, on every platform: a capture is copied from one to the other.
    private const string NotInAName = "\\/:*?\"<>|";

    /// <summary>A process name as its platform names the program: with the extension, once.</summary>
    /// <param name="processName">The name, with or without the extension.</param>
    /// <param name="executableExtension">The extension the platform's programs carry, or empty.</param>
    public static string ExecutableName(string processName, string executableExtension) =>
        executableExtension.Length == 0 || processName.EndsWith(executableExtension, StringComparison.OrdinalIgnoreCase)
            ? processName
            : processName + executableExtension;

    /// <summary>A record as 1.x writes it into its file.</summary>
    /// <param name="session">What <see cref="Build"/> made.</param>
    public static string Text(ISession session) => JsonConvert.SerializeObject(session);

    /// <summary>Writes a record into the capture folder, under 1.x's name, and has the index look there.</summary>
    /// <param name="processName">The process it was captured from.</param>
    /// <param name="text">The record as the text of its file.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The file.</returns>
    public async Task<string> WriteAsync(string processName, string text, CancellationToken cancellationToken = default)
    {
        var directory = _index.CaptureDirectory;

        UserFiles.CreateFolder(directory);

        var path = FreePath(directory, FileName(processName, _time.GetLocalNow().DateTime, _executableExtension));
        await _files.SaveAsync(path, text, cancellationToken);

        _logger.LogInformation("Capture written to '{Path}'.", path);

        // The watcher sees the new file too; this makes sure the list does not wait for it.
        _index.Invalidate();

        return path;
    }

    /// <summary>The record as it is stored.</summary>
    /// <param name="request">What was captured.</param>
    public Session Build(CaptureRecordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var runs = request.Runs.Count > 1 ? Chain(request.Runs) : [.. request.Runs.Cast<SessionRun>()];
        var processName = ExecutableName(request.ProcessName, _executableExtension);

        var info = new SessionInfo
        {
            Id = Guid.NewGuid(),
            ProcessName = processName,
            GameName = request.GameName ?? Path.GetFileNameWithoutExtension(processName),
            CreationDate = request.CapturedAt.UtcDateTime,
            AppVersion = typeof(LegacyCaptureRecordWriter).Assembly.GetName().Version,
            ApiInfo = request.GraphicsApi ?? runs.Select(run => run.PresentMonRuntime).FirstOrDefault(),
            PresentationMode = PresentationMode(request, runs),
            DisplayLayer = runs.GetDisplayLayer(),
            FrameWarpStatus = runs.GetFrameWarpStatus(),
            Comment = request.Comment ?? string.Empty,
        };

        if (request.Machine is { } machine)
        {
            info.DeviceName = machine.DeviceName;
            info.Processor = machine.Processor;
            info.GPU = machine.GraphicsCard;
            info.GPUDriverVersion = machine.GraphicsDriver;
            info.SystemRam = machine.Memory;
            info.Motherboard = machine.Mainboard;
            info.OS = machine.OperatingSystem;
            info.ResizableBar = machine.ResizableBar;
            info.WinGameMode = machine.GameMode;
            info.HAGS = machine.HardwareScheduling;
        }

        if (request.System is { } system)
        {
            // The fields 1.x's SaveSessionRunsToFile copies from the first record it aggregates.
            info.DeviceName = system.DeviceName;
            info.Processor = system.Processor;
            info.GPU = system.GPU;
            info.SystemRam = system.SystemRam;
            info.Motherboard = system.Motherboard;
            info.OS = system.OS;
            info.GPUDriverVersion = system.GPUDriverVersion;
            info.AppVersion = system.AppVersion;
            info.ApiInfo = system.ApiInfo;
            info.ResizableBar = system.ResizableBar;
            info.WinGameMode = system.WinGameMode;
            info.HAGS = system.HAGS;
            info.ResolutionInfo = system.ResolutionInfo;
        }

        return new Session
        {
            Hash = Identity(runs),
            Runs = [.. runs],
            Info = info,
        };
    }

    /// <summary>
    /// 1.x's words for the present modes the runs have numbers for. Vulkan's have none, so the request brings the name, or the first
    /// record an aggregate is made of.
    /// </summary>
    private static string? PresentationMode(CaptureRecordRequest request, IReadOnlyList<SessionRun> runs) =>
        request.PresentationMode
        ?? (runs.SelectMany(run => run.CaptureData.PresentMode).Any(mode => mode != (int)EPresentMode.Unknown) ? runs.GetPresentationMode() : null)
        ?? request.System?.PresentationMode;

    /// <summary>The identity a record of these runs is written with.</summary>
    /// <remarks>
    /// 1.x's: the hashes of the runs, sorted and joined. The index refuses a second record of the
    /// same identity, so a caller can ask before it writes whether the record already exists.
    /// </remarks>
    /// <param name="runs">The runs.</param>
    public static string Identity(IEnumerable<ISessionRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        return Sha1(string.Join(",", runs.Select(run => run.Hash).Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// Copies the runs and chains their start times by their frame times, as 1.x does before it
    /// writes several runs into one record.
    /// </summary>
    private static List<SessionRun> Chain(IReadOnlyList<ISessionRun> runs)
    {
        // A copy: the runs also sit in the history, which must keep its own times.
        var copies = JsonConvert.DeserializeObject<List<SessionRun>>(JsonConvert.SerializeObject(runs)) ?? [];
        var start = 0d;

        foreach (var run in copies)
        {
            var data = run.CaptureData;

            for (var i = 0; i < data.MsBetweenPresents.Length; i++)
            {
                data.TimeInSeconds[i] = start;
                start += 1E-03 * data.MsBetweenPresents[i];
            }
        }

        // Sensor data only where every run carries some, as in 1.x, and then on the same timeline: its
        // measure times are rebuilt as the running sum of the intervals between them.
        if (copies.Any(run => run.SensorData2 is null || !run.SensorData2.ContainsKey(nameof(SessionSensorData2.BetweenMeasureTime))))
        {
            foreach (var run in copies)
            {
                run.SensorData2 = null;
            }
        }
        else
        {
            var measured = 0d;

            foreach (var run in copies)
            {
                var sensors = run.SensorData2!;
                var intervals = sensors.BetweenMeasureTime.Values.ToArray();

                if (!sensors.ContainsKey(nameof(SessionSensorData2.MeasureTime)))
                {
                    sensors.Add(nameof(SessionSensorData2.MeasureTime), new SessionSensorEntry(nameof(SessionSensorData2.MeasureTime), "Time"));
                }

                var times = sensors.MeasureTime.Values;
                times.Clear();

                foreach (var interval in intervals)
                {
                    measured += interval;
                    times.AddLast(measured);
                }
            }
        }

        return copies;
    }

    /// <summary>The path for a new file in a folder, with a number where the name is taken.</summary>
    /// <param name="directory">The folder.</param>
    /// <param name="fileName">The name.</param>
    public static string FreePath(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);

        for (var number = 2; UserFiles.Exists(path); number++)
        {
            path = Path.Combine(directory, $"{stem}-{number}.json");
        }

        return path;
    }

    /// <summary>1.x's <c>GetSha1</c>: upper-case hex of the ASCII text.</summary>
    private static string Sha1(string value) => Convert.ToHexString(SHA1.HashData(Encoding.ASCII.GetBytes(value)));
}
