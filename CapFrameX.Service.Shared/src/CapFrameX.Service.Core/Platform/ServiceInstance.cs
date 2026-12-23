using System.Diagnostics;

namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// The one service of a runtime directory, for as long as it runs.
/// </summary>
/// <remarks>
/// <para>
/// What two services must not share is that directory: the second one's token and port would replace the
/// first one's, and its end would delete them. So the claim is an open file in it, not a name derived from
/// the program: a portable copy, which has a directory of its own, runs beside an installed service, and
/// two sessions of one user, which share the directory, do not get two services.
/// </para>
/// <para>
/// The system gives the file back however the process ends. The file itself stays: deleting it would let a
/// second service open a new one while a third still waits for the old.
/// </para>
/// </remarks>
public sealed class ServiceInstance : IDisposable
{
    /// <summary>Name of the file inside the runtime directory.</summary>
    public const string FileName = "service.lock";

    /// <summary>
    /// How long a start waits for a service that is just ending, or for a program that looks into the
    /// file, as virus scanners do with a new one.
    /// </summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    private readonly FileStream _claim;

    private ServiceInstance(FileStream claim) => _claim = claim;

    /// <summary>Claims the runtime directory.</summary>
    /// <param name="paths">Supplies the runtime directory.</param>
    /// <param name="patience">How long to wait for it; <see cref="Patience"/> when left out.</param>
    /// <returns>The claim, to be kept until the service has ended; <c>null</c> where another service has it.</returns>
    public static ServiceInstance? Claim(IAppPaths paths, TimeSpan? patience = null)
    {
        ArgumentNullException.ThrowIfNull(paths);

        Directory.CreateDirectory(paths.RuntimeDirectory);

        var path = Path.Combine(paths.RuntimeDirectory, FileName);
        var waited = Stopwatch.StartNew();

        while (true)
        {
            try
            {
                return new ServiceInstance(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            }
            catch (IOException exception) when (exception.GetType() == typeof(IOException))
            {
                // Open elsewhere. A folder that is gone and the like have exceptions of their own and are no sign of a service.
                if (waited.Elapsed >= (patience ?? Patience))
                {
                    return null;
                }
            }

            Thread.Sleep(Pause);
        }
    }

    /// <summary>What a second start says before it ends: that there is a service, and where it answers.</summary>
    /// <param name="paths">Supplies the runtime directory.</param>
    public static string DescribeRunning(IAppPaths paths) =>
        ServiceEndpointFile.Read(paths) is { } port
            ? $"another CapFrameX service is running and answers at http://127.0.0.1:{port}."
            : "another CapFrameX service is starting or ending; it has not said where it answers.";

    /// <summary>Gives the directory to the next service.</summary>
    public void Dispose() => _claim.Dispose();
}
