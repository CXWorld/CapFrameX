namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// Says that the user has ended CapFrameX, for a window that is still open: by "Exit" of the icon or of the window, not by an error, a logoff or the
/// system that starts the service anew.
/// </summary>
/// <remarks>
/// The window cannot tell these apart by the service being gone, and what it has to do differs: after "Exit" it closes too, after everything else it
/// stays, says so and offers to start the service again. The file has nothing in it, and goes when the next service says where it answers.
/// Its time counts: one that is older than the port of a service (<see cref="ServiceEndpointFile"/>) is no news about that one.
/// </remarks>
public static class ServiceExitFile
{
    /// <summary>Name of the file inside the runtime directory.</summary>
    public const string FileName = "service.exit";

    /// <summary>Leaves it, before the service begins to end.</summary>
    /// <param name="paths">Supplies the runtime directory.</param>
    public static void Leave(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        try
        {
            UserFiles.CreateFolder(paths.RuntimeDirectory);
            UserFiles.WriteText(Path.Combine(paths.RuntimeDirectory, FileName), string.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The window stays and says that the service is gone. That is no reason not to end.
        }
    }

    /// <summary>Removes that of the service before this one.</summary>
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
            // Somebody else has it open. The window goes by its time, so this service is not taken for one that was ended.
        }
    }
}
