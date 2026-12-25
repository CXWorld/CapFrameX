using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Files;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>
/// Tidies up what CapFrameX 1.x leaves in the user's folders and nobody needs once 2.0 has taken its place: the packages of its updates
/// and the index of its records.
/// </summary>
/// <remarks>
/// <para>
/// The setup removes 1.x and leaves the user's folders alone, because it is an administrator and a link in one of them could lead it
/// elsewhere. The service does it with the user's rights (Windows service plan 4, rule 9).
/// </para>
/// <para>
/// Only these, by their names. 1.x's settings say where its captures are, which the first start asks about, and they, its overlay designs and
/// its sensor settings are what a user finds again who goes back to 1.9. The index is a cache: 1.9 reads the captures once more without it.
/// </para>
/// <para>
/// Only for a 2.0 that a setup has installed, and only once Windows knows of no 1.x any more. A portable copy or a developer's build has
/// taken nobody's place. A portable 1.x has all of this beside itself, where nobody looks.
/// </para>
/// <para>
/// With every start, since it costs a look at two names where there is nothing. When 2.0 gets updates of its own, their packages must not
/// go into the folder of 1.x's.
/// </para>
/// </remarks>
public sealed class CapFrameX1Leftovers : BackgroundService
{
    /// <summary>Where 1.x keeps what belongs to its user, relative to the roaming profile.</summary>
    public const string Folder = "CapFrameX";

    /// <summary>Its index of the records it has read.</summary>
    public const string RecordIndex = @"Configuration\RecordInfoIndex.json";

    /// <summary>The folder of its updates.</summary>
    public const string Updates = "Updates";

    /// <summary>What it puts there: packages, one that was not downloaded to its end, and the note of what to install with the next start.</summary>
    private static readonly string[] UpdateFiles = ["*.exe", "*.msi", "*.part", "pending-update.json"];

    private readonly IInstallation _installation;
    private readonly ILogger<CapFrameX1Leftovers> _logger;
    private readonly string _folder;
    private readonly Func<bool> _isInstalled;

    /// <summary>Creates it.</summary>
    /// <param name="installation">How this service came onto the PC.</param>
    /// <param name="logger">Hears what was removed.</param>
    /// <param name="roaming">The roaming profile; the current user's by default.</param>
    /// <param name="isInstalled">Whether a 1.x is installed; asks Windows by default.</param>
    public CapFrameX1Leftovers(IInstallation installation, ILogger<CapFrameX1Leftovers> logger, string? roaming = null, Func<bool>? isInstalled = null)
    {
        _installation = installation ?? throw new ArgumentNullException(nameof(installation));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _folder = Path.Combine(roaming ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Folder);
        _isInstalled = isInstalled ?? (() => InstalledPackages.HasCapFrameX1());
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Nobody waits for this.
        await Task.Yield();

        try
        {
            TidyUp();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "What CapFrameX 1.x left in '{Folder}' could not be looked at.", _folder);
        }
    }

    /// <summary>Removes it, if it is there and nobody's any more.</summary>
    /// <returns>How many files were removed.</returns>
    public int TidyUp()
    {
        if (_installation.Kind != InstallationKind.System)
        {
            return 0;
        }

        var updates = Path.Combine(_folder, Updates);
        var hasFolder = UserFiles.FolderExists(updates);
        var files = new List<string>();

        if (hasFolder && LeadsNowhereElse(updates))
        {
            files.AddRange(UpdateFiles.SelectMany(name => UserFiles.List(updates, name)));
        }

        if (UserFiles.Exists(Path.Combine(_folder, RecordIndex)))
        {
            files.Add(Path.Combine(_folder, RecordIndex));
        }

        // Asked last, since it is asked of Windows, and there is nothing to be done on most PCs.
        if ((files.Count == 0 && !hasFolder) || _isInstalled())
        {
            return 0;
        }

        var removed = files.Count(Remove);

        if (hasFolder && LeadsNowhereElse(updates) && UserFiles.List(updates, "*").Count == 0)
        {
            RemoveFolder(updates);
        }

        if (removed > 0)
        {
            _logger.LogInformation("Removed {Count} file(s) that CapFrameX 1.x left behind: its updates and its record index.", removed);
        }

        return removed;
    }

    /// <summary>
    /// Whether the folder is one and no link. The user's own rights would keep us out of others' folders behind it, but not out of his own.
    /// </summary>
    private bool LeadsNowhereElse(string updates) =>
        UserFiles.Access.Use(updates, () =>
            RealPath.Of(_folder) is { } above
            && string.Equals(RealPath.Of(updates), Path.Combine(above, Updates), StringComparison.OrdinalIgnoreCase));

    private bool Remove(string file)
    {
        try
        {
            UserFiles.Delete(file);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation("'{File}' of CapFrameX 1.x could not be removed: {Reason}", file, exception.Message);

            return false;
        }
    }

    private void RemoveFolder(string folder)
    {
        try
        {
            UserFiles.DeleteEmptyFolder(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another folder is in it, or somebody has it open. It does no harm.
            _logger.LogDebug("'{Folder}' stays: {Reason}", folder, exception.Message);
        }
    }
}
