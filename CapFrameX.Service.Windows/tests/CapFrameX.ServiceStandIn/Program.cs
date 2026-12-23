using System.Collections;
using System.Runtime.InteropServices;
using System.Text.Json;

// Writes down what it was started with, beside itself, and does what the file "do.txt" there says: "exit <code>", or "wait" until
// somebody makes a file "go.txt".

var folder = AppContext.BaseDirectory;
var told = File.Exists(Path.Combine(folder, "do.txt")) ? File.ReadAllText(Path.Combine(folder, "do.txt")).Trim() : "exit 0";

Write("said.json", new Said(
    Environment.ProcessId,
    Environment.GetCommandLineArgs()[1..],
    Environment.CurrentDirectory,
    GetConsoleWindow() != 0,
    Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!)));

if (told == "wait")
{
    for (var i = 0; i < 3000 && !File.Exists(Path.Combine(folder, "go.txt")); i++)
    {
        Thread.Sleep(10);
    }

    Write("ended.json", DateTime.UtcNow);

    return 0;
}

return unchecked((int)long.Parse(told["exit ".Length..]));

// Whoever sees the file finds all of it.
void Write(string name, object what)
{
    var path = Path.Combine(folder, name);
    File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(what));
    File.Move(path + ".tmp", path, overwrite: true);
}

[DllImport("kernel32.dll")]
static extern nint GetConsoleWindow();

internal sealed record Said(int Pid, string[] Arguments, string Folder, bool HasWindow, Dictionary<string, string> Environment);
