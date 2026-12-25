using Microsoft.Data.Sqlite;

namespace CapFrameX.Service.Data;

/// <summary>Plain statements for what lies beneath the model: the head of the file, its size, its tables. None of them has a text from outside.</summary>
internal static class Sql
{
    public static void Run(SqliteConnection database, string statement)
    {
        using var command = Command(database, statement);
        command.ExecuteNonQuery();
    }

    public static long Number(SqliteConnection database, string question)
    {
        using var command = Command(database, question);

        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public static IReadOnlyList<string> Texts(SqliteConnection database, string question)
    {
        using var command = Command(database, question);
        using var reader = command.ExecuteReader();
        var found = new List<string>();

        while (reader.Read())
        {
            found.Add(reader.GetString(0));
        }

        return found;
    }

    /// <summary>The names of the tables with something of the user's in them, or that could have.</summary>
    public static IReadOnlyList<string> Tables(SqliteConnection database) => Texts(
        database, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' AND name NOT LIKE '\\_\\_EF%' ESCAPE '\\' ORDER BY name");

    /// <summary>A name as a statement has it.</summary>
    public static string Quoted(string name) => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static SqliteCommand Command(SqliteConnection database, string text)
    {
        var command = database.CreateCommand();
        command.CommandText = text;

        return command;
    }
}
