using System.Buffers.Binary;
using CapFrameX.Service.Core.Platform;
using Microsoft.Data.Sqlite;

namespace CapFrameX.Service.Data;

/// <summary>What a file with a database in it is to CapFrameX.</summary>
internal enum DatabaseKind
{
    /// <summary>A database like any other: the one the service works with, or one that is none of its copies.</summary>
    Ordinary = 0,

    /// <summary>A copy the service made, and the change it was made for is not through.</summary>
    CopyOfUnfinishedChange = 0x43667855,

    /// <summary>A copy the service made, and the change it was made for is.</summary>
    CopyOfDoneChange = 0x43667844,
}

/// <summary>
/// The two numbers SQLite leaves to programs in the head of a database: which version of CapFrameX worked with it last, and whether it is one of the
/// service's copies. They are no part of its form, so no migration knows of them, and they can be read without opening the database.
/// </summary>
/// <param name="Kind">What it is.</param>
/// <param name="Version">The version, where one has said so.</param>
internal readonly record struct DatabaseStamp(DatabaseKind Kind, Version? Version)
{
    /// <summary>The version of this service.</summary>
    public static Version Current { get; } = typeof(DatabaseStamp).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);

    /// <summary>Reads both from a file that nobody has open.</summary>
    /// <param name="path">The file.</param>
    /// <returns><c>null</c> where it is no database, or cannot be read.</returns>
    public static DatabaseStamp? Read(string path)
    {
        Span<byte> head = stackalloc byte[72];

        try
        {
            using var file = UserFiles.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            if (file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || !head.StartsWith("SQLite format 3\0"u8))
            {
                return null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return Of(BinaryPrimitives.ReadInt32BigEndian(head[68..]), BinaryPrimitives.ReadInt32BigEndian(head[60..]));
    }

    /// <summary>Reads both from a database that is open.</summary>
    /// <param name="database">The connection.</param>
    public static DatabaseStamp Read(SqliteConnection database) =>
        Of((int)Sql.Number(database, "PRAGMA application_id"), (int)Sql.Number(database, "PRAGMA user_version"));

    /// <summary>Says what a file is.</summary>
    /// <param name="database">The connection to it.</param>
    /// <param name="kind">What it is.</param>
    public static void Write(SqliteConnection database, DatabaseKind kind) => Sql.Run(database, $"PRAGMA application_id = {(int)kind}");

    /// <summary>Says which version works with a database.</summary>
    /// <param name="database">The connection to it.</param>
    /// <param name="version">The version.</param>
    public static void Write(SqliteConnection database, Version version) => Sql.Run(database, $"PRAGMA user_version = {Number(version)}");

    // As the setup has it, patch and revision stay below 100 and 1000: 2.0.5.15 is 20005015.
    private static int Number(Version version) =>
        version is { Major: >= 0 and < 200, Minor: >= 0 and < 100, Build: >= 0 and < 100, Revision: >= 0 and < 1000 }
            ? (((version.Major * 100) + version.Minor) * 100000) + (version.Build * 1000) + version.Revision
            : 0;

    private static DatabaseStamp Of(int kind, int version) => new(
        Enum.IsDefined((DatabaseKind)kind) ? (DatabaseKind)kind : DatabaseKind.Ordinary,
        version > 0 ? new Version(version / 10000000, version / 100000 % 100, version / 1000 % 100, version % 1000) : null);
}
