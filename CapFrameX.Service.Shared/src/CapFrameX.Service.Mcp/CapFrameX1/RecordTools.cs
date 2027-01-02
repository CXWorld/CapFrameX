#nullable enable

using System.ComponentModel;
using CapFrameX.Data.Session.Classes;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Mcp.Attributes;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Data;
using Microsoft.EntityFrameworkCore;
using StoredSession = CapFrameX.Service.Data.Models.Session;

// Under the name 1.9's tools know it by.
namespace CapFrameX.Mcp.Tools;

/// <summary>
/// The captures, for the tools of 1.9: there an id is the path of a file, here it is the capture's identity in the database.
/// </summary>
/// <param name="context">The captures.</param>
/// <param name="analyzer">Reads the frames of one.</param>
[McpServerToolType]
public sealed class RecordTools(CapFrameXDbContext context, RecordAnalyzer analyzer)
{
    /// <summary>Lists the captures, newest first.</summary>
    [McpServerTool(Name = "cfx_list_records", ReadOnly = true,
        Description = "Lists the captures CapFrameX knows, newest first. Each has an 'id', which cfx_get_record, cfx_get_metrics and the other record tools take.")]
    public List<RecordSummary> ListRecords(
        [Description("Optional case-insensitive substring filter on game name or process name")] string? filter = null,
        [Description("Optional limit on number of records returned. 0 or omitted = no limit.")] int limit = 0)
    {
        var records = context.Sessions.AsNoTracking().OrderByDescending(record => record.CreatedAt).AsEnumerable()
            .Where(record => string.IsNullOrEmpty(filter)
                || record.GameName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || record.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase));

        return [.. (limit > 0 ? records.Take(limit) : records).Select(Summary)];
    }

    /// <summary>Everything a capture says about itself.</summary>
    [McpServerTool(Name = "cfx_get_record", ReadOnly = true,
        Description = "Returns full metadata for a single record (system info, run count, settings) given its id from cfx_list_records.")]
    public RecordDetail GetRecord([Description("Record id as returned by cfx_list_records")] string id)
    {
        var record = Find(id) ?? throw new InvalidOperationException($"There is no record '{id}'. cfx_list_records lists them.");
        var info = Info(record);
        var summary = Summary(record);

        return new RecordDetail
        {
            Id = summary.Id,
            Game = summary.Game,
            ProcessName = summary.ProcessName,
            RecordedAt = summary.RecordedAt,
            DurationSec = summary.DurationSec,
            Comment = summary.Comment,
            Hash = summary.Hash,
            Runs = record.RunCount ?? 0,
            ApiInfo = info.ApiInfo,
            Resolution = info.ResolutionInfo,
            PresentationMode = info.PresentationMode,
            ResizableBar = info.ResizableBar,
            Hags = info.HAGS,
            WinGameMode = info.WinGameMode,
            System = new RecordSystemInfo
            {
                Cpu = info.Processor,
                Gpu = info.GPU,
                Ram = info.SystemRam,
                Motherboard = info.Motherboard,
                Os = info.OS,
                GpuDriver = info.GPUDriverVersion,
            },
        };
    }

    /// <summary>A capture whose frames are read when somebody looks at them, or <c>null</c> when there is none.</summary>
    /// <remarks>A tool that looks for a game goes through all captures, and their frames are most of what there is to read.</remarks>
    internal ISession? SafeLoad(string id) => Find(id) is { } record ? new LateSession(Info(record), record.Hash, () => Frames(record.Id)) { Summary = Summary(record) } : null;

    /// <summary>What the tools show of a capture in a list.</summary>
    internal static RecordSummary BuildSummary(string id, ISession session) =>
        session is LateSession { Summary: { } known } ? known : new RecordSummary { Id = id, Game = session.Info.GameName, ProcessName = session.Info.ProcessName };

    /// <summary>The captures in the place of 1.9's folder of files.</summary>
    internal RecordFolder ResolveRecordsDirectory() => new(context.Sessions.AsNoTracking()
        .Select(record => new { record.Id, record.CreatedAt }).AsEnumerable()
        .Select(record => new RecordEntry(record.Id.ToString(), record.CreatedAt)).ToArray());

    private IList<ISessionRun> Frames(Guid id)
    {
        var load = analyzer.LoadAsync(id).GetAwaiter().GetResult();

        return load.Session?.Runs ?? throw new InvalidOperationException(load.Error ?? "The record cannot be read.");
    }

    private StoredSession? Find(string? id) => Guid.TryParse(id, out var identity) ? context.Sessions.AsNoTracking().FirstOrDefault(record => record.Id == identity) : null;

    private static RecordSummary Summary(StoredSession record) => new()
    {
        Id = record.Id.ToString(),
        Game = record.GameName,
        ProcessName = record.ProcessName,
        RecordedAt = record.CreatedAt,
        DurationSec = Math.Round(record.DurationSeconds ?? 0, 2),
        Comment = record.Comment,
        Hash = record.Hash,
    };

    private static SessionInfo Info(StoredSession record) => new()
    {
        GameName = record.GameName,
        ProcessName = record.ProcessName,
        CreationDate = record.CreatedAt,
        Comment = record.Comment,
        Processor = record.Processor,
        Motherboard = record.Motherboard,
        SystemRam = record.SystemRam,
        GPU = record.Gpu,
        GPUDriverVersion = record.GpuDriverVersion,
        OS = record.Os,
        ApiInfo = record.ApiInfo,
        PresentationMode = record.PresentationMode,
        ResolutionInfo = record.ResolutionInfo,
        ResizableBar = Switch(record.ResizableBar),
        HAGS = Switch(record.Hags),
        WinGameMode = Switch(record.WinGameMode),
    };

    private static string? Switch(bool? on) => on is null ? null : on.Value ? "Enabled" : "Disabled";

    private sealed class LateSession(SessionInfo info, string? hash, Func<IList<ISessionRun>> frames) : ISession
    {
        private IList<ISessionRun>? _runs;

        public RecordSummary? Summary { get; init; }

        public string Hash { get; set; } = hash ?? string.Empty;

        public ISessionInfo Info { get; set; } = info;

        public IList<ISessionRun> Runs
        {
            get => _runs ??= frames();
            set => _runs = value;
        }
    }
}

/// <summary>The captures as the tools of 1.9 go through the files of a folder.</summary>
internal sealed class RecordFolder(IReadOnlyList<RecordEntry> records)
{
    public bool Exists => true;

    public IReadOnlyList<RecordEntry> EnumerateFiles(string pattern, SearchOption option) => records;
}

/// <summary>A capture in the place of a file.</summary>
internal sealed record RecordEntry(string FullName, DateTime LastWriteTimeUtc);

/// <summary>Whether a text is the id of a capture. Whether there is such a capture shows when it is read.</summary>
internal static class McpRecordPath
{
    public static bool Exists(string id) => Guid.TryParse(id, out _);
}
