using System.Runtime.InteropServices;

namespace CapFrameX.Service.Api.Hosting;

/// <summary>
/// The end of the service when somebody else sets the time: the terminal is closed, the user logs off, the PC shuts down.
/// </summary>
/// <remarks>
/// <para>
/// Whoever says so ends the process as soon as he has his answer. So the answer waits until the service has stopped the way it
/// always does - the capture written, PresentMon, the overlay and the driver given back, token and port taken away - and the
/// host has said so with <see cref="Completed"/>.
/// </para>
/// <para>
/// A host catches Ctrl+C and the request to terminate by itself, but not that its terminal goes away. This does.
/// </para>
/// </remarks>
public sealed class ServiceEnd : IDisposable
{
    /// <summary>How long the answer waits at most: what Windows gives a program, less what it takes to leave.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(4.8);

    private readonly ManualResetEventSlim _completed = new();
    private readonly Action _stop;
    private readonly PosixSignalRegistration _terminalClosed;

    /// <summary>Begins to listen for the end of the terminal.</summary>
    /// <param name="stop">Asks the service to stop; may be called more than once.</param>
    public ServiceEnd(Action stop)
    {
        _stop = stop ?? throw new ArgumentNullException(nameof(stop));
        _terminalClosed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, OnTerminalClosed);
    }

    /// <summary>Asks the service to stop and waits until it has.</summary>
    /// <param name="patience">How long; <see cref="Patience"/> when left out.</param>
    /// <returns>Whether it had stopped by then.</returns>
    public bool StopAndWait(TimeSpan? patience = null)
    {
        _stop();

        return _completed.Wait(patience ?? Patience);
    }

    /// <summary>Everything is given back, the log is written: the process may be ended now.</summary>
    public void Completed() => _completed.Set();

    /// <inheritdoc />
    public void Dispose() => _terminalClosed.Dispose();

    private void OnTerminalClosed(PosixSignalContext context)
    {
        // Else the process ends right here.
        context.Cancel = true;
        StopAndWait();
    }
}
