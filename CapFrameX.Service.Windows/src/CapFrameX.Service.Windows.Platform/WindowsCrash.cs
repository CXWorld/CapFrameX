using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace CapFrameX.Service.Windows.Platform;

/// <summary>What Windows has written down about the end of a program that could not say anything itself.</summary>
/// <param name="At">When it ended.</param>
/// <param name="Version">The program's version.</param>
/// <param name="Error">What Windows and .NET say about it.</param>
/// <remarks>
/// An error in a driver or in the library of a graphics card ends the process where it stands: no handler of ours runs. Windows then writes the module and the
/// address into its event log, and .NET the stack where it still can. A program that somebody ended in the task manager is not in there.
/// </remarks>
public sealed record WindowsCrash(DateTimeOffset At, Version? Version, string Error)
{
    private const int ProgramEnded = 1000;
    private const int MostEntries = 200;

    /// <summary>The last end with an error of a program.</summary>
    /// <param name="program">Its path: another copy of it is another program.</param>
    /// <param name="since">Not before that.</param>
    /// <returns><c>null</c> where there is none, or the event log cannot be read.</returns>
    public static WindowsCrash? Find(string program, DateTimeOffset since)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);

        var time = since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        var query = new EventLogQuery(
            "Application",
            PathType.LogName,
            "*[System[((Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='.NET Runtime'] and (EventID=1023 or EventID=1025 or EventID=1026))) "
            + $"and TimeCreated[@SystemTime>='{time}']]]") { ReverseDirection = true };

        return Among(program, Read(query, since));
    }

    /// <summary>The last end with an error of a program without .NET, after a moment.</summary>
    /// <param name="program">Its path.</param>
    /// <param name="moment">The moment.</param>
    /// <param name="first">The first version that counts: CapFrameX 1.x had a program of the same name in the same place.</param>
    public static WindowsCrash? FindNative(string program, DateTimeOffset moment, Version first)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentNullException.ThrowIfNull(first);

        var time = moment.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        var query = new EventLogQuery(
            "Application",
            PathType.LogName,
            $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[@SystemTime>='{time}']]]") { ReverseDirection = true };

        return AmongNative(program, Read(query, moment), moment, first);
    }

    /// <summary>The last end of a program without .NET among entries of the event log.</summary>
    /// <param name="program">Its path.</param>
    /// <param name="entries">The entries, the newest first.</param>
    /// <param name="moment">Only after that.</param>
    /// <param name="first">The first version that counts.</param>
    internal static WindowsCrash? AmongNative(
        string program, IReadOnlyList<(int Id, DateTimeOffset At, IReadOnlyList<string> Values)> entries, DateTimeOffset moment, Version first) =>
        Among(program, [.. entries.Where(entry =>
            entry.Id == ProgramEnded && entry.At > moment && entry.Values.Count > 1 && Version.TryParse(entry.Values[1], out var version) && version >= first)]);

    private static List<(int Id, DateTimeOffset At, IReadOnlyList<string> Values)> Read(EventLogQuery query, DateTimeOffset since)
    {
        var entries = new List<(int Id, DateTimeOffset At, IReadOnlyList<string> Values)>();

        try
        {
            using var reader = new EventLogReader(query);

            while (entries.Count < MostEntries && reader.ReadEvent() is { } entry)
            {
                using (entry)
                {
                    entries.Add((
                        entry.Id,
                        entry.TimeCreated is { } at ? new DateTimeOffset(at.ToUniversalTime(), TimeSpan.Zero) : since,
                        [.. entry.Properties.Select(property => Convert.ToString(property.Value, CultureInfo.InvariantCulture) ?? "")]));
                }
            }
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return [];
        }

        return entries;
    }

    /// <summary>The last end of a program among entries of the event log.</summary>
    /// <param name="program">Its path.</param>
    /// <param name="entries">The entries, the newest first.</param>
    internal static WindowsCrash? Among(string program, IReadOnlyList<(int Id, DateTimeOffset At, IReadOnlyList<string> Values)> entries)
    {
        (int Id, DateTimeOffset At, IReadOnlyList<string>? Values) ofWindows = entries.FirstOrDefault(entry =>
            entry.Id == ProgramEnded && entry.Values.Count > 10 && entry.Values[10].Equals(program, StringComparison.OrdinalIgnoreCase));
        (int Id, DateTimeOffset At, IReadOnlyList<string>? Values) ofRuntime = entries.FirstOrDefault(entry => entry.Id != ProgramEnded && entry.Values.Count > 0
            && IsOf(program, entry.Values[0]));

        if (ofWindows.Values is null && ofRuntime.Values is null)
        {
            return null;
        }

        // .NET writes just before Windows does. One that is far from it belongs to another end.
        if (ofWindows.Values is not null && ofRuntime.Values is not null && (ofWindows.At - ofRuntime.At).Duration() > TimeSpan.FromMinutes(1))
        {
            if (ofWindows.At > ofRuntime.At)
            {
                ofRuntime = default;
            }
            else
            {
                ofWindows = default;
            }
        }

        var lines = new List<string>();

        if (ofWindows.Values is { } values)
        {
            lines.Add($"Error {values[6]} in {values[3]} {values[4]} at {values[7]}, as Windows says.");
        }

        if (ofRuntime.Values is { } said)
        {
            lines.Add(said[0].Trim());
        }

        return new WindowsCrash(
            ofWindows.Values is null ? ofRuntime.At : ofWindows.At,
            Version.TryParse(ofWindows.Values?[1], out var version) ? version : null,
            string.Join("\n", lines));
    }

    /// <summary>.NET names the program in every entry, and its path only where it could not even be started.</summary>
    private static bool IsOf(string program, string text) =>
        text.Contains($"Application: {Path.GetFileName(program)}", StringComparison.OrdinalIgnoreCase)
        && (!text.Contains("\nPath: ", StringComparison.Ordinal) || text.Contains($"\nPath: {program}", StringComparison.OrdinalIgnoreCase));
}
