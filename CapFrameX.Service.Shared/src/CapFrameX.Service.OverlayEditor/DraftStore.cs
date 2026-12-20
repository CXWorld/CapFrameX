using System.Text;
using System.Text.Json;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.OverlayEditor;

/// <summary>A design with edits nobody has saved.</summary>
/// <param name="Session">The session's id, which a page that has it open goes on with.</param>
/// <param name="Revision">The session's revision.</param>
/// <param name="Base">The revision of the profile it was opened from.</param>
/// <param name="Saved">The fingerprint of the design as it was saved last, whatever it is called (<see cref="EditingSession.SavedFingerprint"/>).</param>
/// <param name="Design">The design as it stands.</param>
internal sealed record Draft(string Session, int Revision, string Base, string Saved, string Design);

/// <summary>
/// Keeps unsaved edits over an end of the service, whether it was asked to end or not: a file for each design that has some,
/// named after its profile, written with every edit and deleted once there is nothing to save any more.
/// </summary>
/// <remarks>
/// The folder is beside the one with the user's designs and not in it: a file there is a design of his own.
/// A file that holds no edits is put aside under another name: it is said once, and nothing of it is lost.
/// The steps back are not kept. A failure to write costs the edits only when the service ends before they are saved, so it
/// is logged and refuses nothing.
/// </remarks>
/// <param name="paths">Where the folder lives.</param>
/// <param name="logger">Records files that cannot be read or written.</param>
internal sealed class DraftStore(IAppPaths paths, ILogger logger)
{
    /// <summary>The folder's name inside the configuration directory.</summary>
    internal const string FolderName = "OverlayDrafts";

    private const string AsideExtension = ".damaged";

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web);

    private string Folder => Path.Combine(paths.ConfigurationDirectory, FolderName);

    /// <summary>The drafts there are, by the profile each belongs to.</summary>
    public IReadOnlyList<(string ProfileId, Draft Draft)> Read()
    {
        var drafts = new List<(string, Draft)>();

        try
        {
            foreach (var file in Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json").Order(StringComparer.Ordinal) : Enumerable.Empty<string>())
            {
                if (Read(file) is { } draft)
                {
                    drafts.Add((Path.GetFileNameWithoutExtension(file), draft));
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Overlay editor: the unsaved edits in '{Folder}' could not be read.", Folder);
        }

        return drafts;
    }

    /// <summary>Keeps the edits of a profile.</summary>
    /// <param name="profileId">The profile; an id of <c>OverlayProfiles</c>, which is the name of a file.</param>
    /// <param name="draft">The edits.</param>
    public void Write(string profileId, Draft draft)
    {
        var file = FileOf(profileId);

        try
        {
            Directory.CreateDirectory(Folder);

            // Moved into place, so that an end in the middle of it leaves the edits before this one.
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(draft, Format), new UTF8Encoding(false));
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Overlay editor: the unsaved edits could not be written to '{File}'.", file);
        }
    }

    /// <summary>Forgets the edits of a profile: they were saved, or given up.</summary>
    /// <param name="profileId">The profile.</param>
    public void Delete(string profileId)
    {
        var file = FileOf(profileId);

        try
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Overlay editor: '{File}' could not be deleted; its edits come back with the next start.", file);
        }
    }

    /// <summary>Puts the edits of a profile aside that cannot be opened, so that they are not tried again with every start.</summary>
    /// <param name="profileId">The profile.</param>
    /// <returns>Where they are now.</returns>
    public string PutAside(string profileId) => PutFileAside(FileOf(profileId));

    private string PutFileAside(string file)
    {
        try
        {
            File.Move(file, file + AsideExtension, overwrite: true);

            return file + AsideExtension;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return file;
        }
    }

    private string FileOf(string profileId) => Path.Combine(Folder, profileId + ".json");

    private Draft? Read(string file)
    {
        try
        {
            if (JsonSerializer.Deserialize<Draft>(File.ReadAllText(file), Format) is { Session.Length: > 0, Design.Length: > 0, Base: not null, Saved: not null, Revision: > 0 } draft)
            {
                return draft;
            }

            logger.LogWarning("Overlay editor: a file among the unsaved edits holds none and is now '{File}'.", PutFileAside(file));
        }
        catch (JsonException exception)
        {
            logger.LogWarning("Overlay editor: a file among the unsaved edits is damaged and is now '{File}': {Reason}", PutFileAside(file), exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Overlay editor: the unsaved edits in '{File}' could not be read.", file);
        }

        return null;
    }
}
