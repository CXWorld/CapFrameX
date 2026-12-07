using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CapFrameX
{
    /// <summary>
    /// What a CapFrameX session was doing when it last wrote its <see cref="SessionMarker"/>.
    /// </summary>
    public enum SessionPhase
    {
        /// <summary>
        /// Started and running.
        /// </summary>
        Running,

        /// <summary>
        /// In its own shutdown sequence.
        /// </summary>
        ShuttingDown,

        /// <summary>
        /// Windows ends the user session (shutdown, restart or sign-out) and may end CapFrameX
        /// before its shutdown sequence finishes.
        /// </summary>
        WindowsSessionEnding
    }

    /// <summary>
    /// A running CapFrameX session as its marker file records it.
    /// </summary>
    /// <param name="ProcessId">The process of the session.</param>
    /// <param name="StartedUtc">When that process started.</param>
    /// <param name="Version">The CapFrameX version it ran.</param>
    /// <param name="Phase">What it was doing when the marker was written last.</param>
    public sealed record SessionMarker(int ProcessId, DateTime StartedUtc, string Version, SessionPhase Phase);

    /// <summary>
    /// The file that exists while a CapFrameX session runs, beside its logs. The shutdown sequence
    /// deletes it as its last step, so a start that finds one knows that the previous session
    /// ended without finishing its shutdown. That is what a native crash or a stack overflow look
    /// like from outside: both end the process before any .NET handler can show the crash dialog
    /// or write a line, and so do another program ending the process and a power loss.
    /// <see cref="UnexpectedExitReport"/> then asks the Windows event log what happened.
    /// </summary>
    public sealed class SessionMarkerFile
    {
        /// <summary>
        /// The file name of the marker. It does not end in .log, so the log roller never deletes it.
        /// </summary>
        public const string FileName = "CapFrameX.session.json";

        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>
        /// The marker file in <paramref name="directory"/>.
        /// </summary>
        public SessionMarkerFile(string directory)
        {
            FilePath = Path.Combine(directory, FileName);
        }

        /// <summary>
        /// The full path of the marker file.
        /// </summary>
        public string FilePath { get; }

        /// <summary>
        /// The marker a session left behind, or null when there is none.
        /// </summary>
        public SessionMarker Read()
        {
            if (!File.Exists(FilePath))
                return null;

            return JsonSerializer.Deserialize<SessionMarker>(File.ReadAllText(FilePath), SerializerOptions);
        }

        /// <summary>
        /// Writes <paramref name="marker"/>. The new content replaces the file in one step, so a
        /// crash while writing leaves the previous marker, never a cut-off one.
        /// </summary>
        public void Write(SessionMarker marker)
        {
            string temporaryPath = FilePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(marker, SerializerOptions));
            File.Move(temporaryPath, FilePath, overwrite: true);
        }

        /// <summary>
        /// Deletes the marker: the session finished its shutdown.
        /// </summary>
        public void Delete()
        {
            File.Delete(FilePath);
        }
    }
}
