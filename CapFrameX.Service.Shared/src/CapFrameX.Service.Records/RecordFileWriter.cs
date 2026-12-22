using System.Text;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Service.Contracts.Records;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CapFrameX.Service.Records;

/// <summary>
/// Writes a CapFrameX capture file back.
/// </summary>
/// <remarks>
/// The capture file is the record, so an edit belongs in it rather than beside it in a database:
/// the user's correction has to survive being copied to another machine, and CapFrameX 1.x has to
/// read it. The format is the one 1.x writes - plain Newtonsoft serialisation of the same model -
/// for the same reason the reader uses that model rather than a new one.
/// </remarks>
public sealed class RecordFileWriter
{
    /// <summary>Extension of the file a half-finished write leaves behind.</summary>
    /// <remarks>
    /// Not <c>.json</c>, so the indexer's scan cannot pick a partial file up as a capture.
    /// </remarks>
    public const string TemporaryExtension = ".tmp";

    /// <summary>Keeps text that looks like a date the text it is.</summary>
    private static readonly JsonSerializerSettings AsWritten = new() { DateParseHandling = DateParseHandling.None };

    /// <summary>
    /// Applies a patch to a capture file and leaves every other field and value in it as it is.
    /// </summary>
    /// <remarks>
    /// The edit goes into the file's JSON, not through the session model. The model reads only what
    /// it knows, so writing it back deleted every field a later CapFrameX had added to the file: a
    /// new comment cost a 1.9.4 capture its Frame Warp data.
    /// </remarks>
    /// <param name="path">Where the capture lives.</param>
    /// <param name="edit">What to change; a field left out is left alone.</param>
    /// <param name="cancellationToken">Cancels the edit.</param>
    /// <returns>Whether anything changed; if not, the file was not written.</returns>
    public async Task<bool> EditAsync(string path, RecordEdit edit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(edit);

        var content = await File.ReadAllTextAsync(path, cancellationToken);
        var capture = JsonConvert.DeserializeObject<JObject>(content, AsWritten);

        if (capture?.GetValue(nameof(ISession.Info), StringComparison.OrdinalIgnoreCase) is not JObject info)
        {
            return false;
        }

        var changed = false;

        changed |= Set(info, nameof(ISessionInfo.GameName), edit.GameName);
        changed |= Set(info, nameof(ISessionInfo.Comment), edit.Comment);
        changed |= Set(info, nameof(ISessionInfo.Processor), edit.Processor);
        changed |= Set(info, nameof(ISessionInfo.GPU), edit.Gpu);
        changed |= Set(info, nameof(ISessionInfo.SystemRam), edit.SystemRam);
        changed |= Set(info, nameof(ISessionInfo.Motherboard), edit.Motherboard);
        changed |= Set(info, nameof(ISessionInfo.ResolutionInfo), edit.ResolutionInfo);

        if (changed)
        {
            await WriteAsync(path, capture.ToString(Formatting.None), cancellationToken);
        }

        return changed;
    }

    /// <summary>
    /// Writes a new capture to its file.
    /// </summary>
    /// <remarks>For a file that exists already, use <see cref="EditAsync"/>.</remarks>
    /// <param name="path">Where the capture will live.</param>
    /// <param name="session">The capture to write.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public async Task SaveAsync(string path, ISession session, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(session);

        await WriteAsync(path, JsonConvert.SerializeObject(session), cancellationToken);
    }

    /// <summary>
    /// Written beside the capture first and moved into place afterwards, because this can overwrite
    /// a file the user cannot get back: a failure halfway through a direct write would leave a
    /// truncated capture where a whole one was.
    /// </summary>
    private static async Task WriteAsync(string path, string content, CancellationToken cancellationToken)
    {
        var temporary = path + TemporaryExtension;

        try
        {
            await File.WriteAllTextAsync(temporary, content, new UTF8Encoding(false), cancellationToken);

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            Delete(temporary);

            throw;
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The original is intact either way; a leftover temporary file is not worth throwing
            // over the failure that caused it.
        }
    }

    private static bool Set(JObject info, string name, string? wanted)
    {
        // Matched like the reader matches them, so the field that was read is the one replaced.
        var property = info.Property(name, StringComparison.OrdinalIgnoreCase);

        if (wanted is null || string.Equals(wanted, (string?)property?.Value, StringComparison.Ordinal))
        {
            return false;
        }

        info[property?.Name ?? name] = wanted;

        return true;
    }
}
