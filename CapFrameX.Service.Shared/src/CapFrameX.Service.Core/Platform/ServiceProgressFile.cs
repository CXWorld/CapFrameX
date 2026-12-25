using System.Globalization;
using System.Text;

namespace CapFrameX.Service.Core.Platform;

/// <summary>What takes a while before the service answers.</summary>
public enum ServiceStep
{
    /// <summary>The database is copied, before an update changes its form. The number says how much of it, in percent.</summary>
    Copying,

    /// <summary>The form of the database is changed. The number only says that it goes on.</summary>
    Changing,

    /// <summary>The database could not be copied, for want of room (<see cref="ServiceExitCode.DatabaseNotCopied"/>). The number says how much it needs, in MB.</summary>
    Needs,
}

/// <summary>
/// Says to a window that waits for the service that it is at work, and at what.
/// </summary>
/// <remarks>
/// The window cannot ask, since nothing answers before the database is up to date, and it takes a service that does not answer for half a minute
/// for one that hangs. So it goes by this file: as long as it changes, somebody works. One that was left by a service that was killed does not.
/// The names are the window's too (<c>endpoint.cpp</c>).
/// </remarks>
public static class ServiceProgressFile
{
    /// <summary>Name of the file inside the runtime directory.</summary>
    public const string FileName = "service.progress";

    /// <summary>Says it.</summary>
    /// <param name="paths">Supplies the runtime directory.</param>
    /// <param name="step">At what.</param>
    /// <param name="number">What the step says it is.</param>
    public static void Say(IAppPaths paths, ServiceStep step, long number)
    {
        ArgumentNullException.ThrowIfNull(paths);

        try
        {
            UserFiles.CreateFolder(paths.RuntimeDirectory);

            // Over what it said before and always as long: written anew it would be empty for a moment, many times in a copy, and the window reads it
            // just then.
            using var file = UserFiles.Open(
                Path.Combine(paths.RuntimeDirectory, FileName), FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            file.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{step.ToString().ToLowerInvariant()} {number}").PadRight(32)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The window says less, or reads it right now. That is no reason to stop.
        }
    }

    /// <summary>Removes it: there is nothing more to say, or it was of the service before this one.</summary>
    /// <param name="paths">Supplies the runtime directory.</param>
    public static void Clear(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        try
        {
            UserFiles.Delete(Path.Combine(paths.RuntimeDirectory, FileName));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // It does not change any more, and the window goes by that.
        }
    }
}
