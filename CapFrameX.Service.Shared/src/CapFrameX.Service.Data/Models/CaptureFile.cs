namespace CapFrameX.Service.Data.Models;

/// <summary>
/// A capture file that was read once and that no record points at.
/// </summary>
/// <remarks>
/// A record either points at its file (<see cref="Session.SourceFilePath"/>) or holds its capture. The files behind the second kind
/// stay where they are, in the folder the service watches as well, and so do copies of a capture and files that are none. Without this
/// table every scan would read all of them again to find out what the last one had found out: for a thousand captures taken over from
/// CapFrameX 1.x that is more than a gigabyte each time a new capture is written.
/// </remarks>
public class CaptureFile
{
    /// <summary>Full path of the file.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Its size when it was read.</summary>
    public long Size { get; set; }

    /// <summary>Its last write time when it was read, in UTC. A file with another size or time is read again.</summary>
    public DateTime ModifiedUtc { get; set; }

    /// <summary>Version of the indexer that read it: a later one may make something of a file this one could not use.</summary>
    public int IndexVersion { get; set; }

    /// <summary>The record that has the capture in the file; <c>null</c> where the file is no capture.</summary>
    public Guid? SessionId { get; set; }

    /// <summary>The record. The line goes with it, so that a copy of a deleted capture is found again.</summary>
    public Session? Session { get; set; }
}
