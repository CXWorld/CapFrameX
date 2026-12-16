using System.Diagnostics;
using CapFrameX.Service.Linux.Capture.FrameSource;

namespace CapFrameX.Service.Linux.Tests.FrameSource;

/// <summary>
/// The <c>/proc</c> reader on a folder laid out like the process file system. What the kernel
/// really writes there - and that .NET reads <c>/proc/&lt;pid&gt;/exe</c> as the link it is - can only
/// be seen on Linux.
/// </summary>
public sealed class ProcFsProcessInspectorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-proc-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly ProcFsProcessInspector _inspector;

    public ProcFsProcessInspectorTests()
    {
        Directory.CreateDirectory(_root);
        _inspector = new ProcFsProcessInspector(_root);
    }

    public void Dispose()
    {
        // Links first: deleting a folder through a junction would take its target along.
        foreach (var link in Directory.EnumerateFileSystemEntries(_root, "exe", SearchOption.AllDirectories))
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }
            else
            {
                File.Delete(link);
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    private string Entry(int processId, string stat)
    {
        var folder = Path.Combine(_root, processId.ToString());

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "stat"), stat);

        return folder;
    }

    /// <summary>
    /// A symbolic link where the system lets the test create one; on Windows without that privilege
    /// a junction, whose target .NET reads through the same property.
    /// </summary>
    private static void Link(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);

            return;
        }
        catch (Exception exception) when (OperatingSystem.IsWindows() && exception is IOException or UnauthorizedAccessException)
        {
        }

        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;

        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
    }

    [Fact]
    public void A_process_with_a_stat_file_runs()
    {
        Entry(4711, "4711 (vkcube) S 4000 4711 4000 0 -1 4194304 1500 0 0 0 12 3 0 0 20 0 5 0 123456 1 1\n");
        Entry(4712, "4712 (Cyberpunk2077.e) R 1 4712 4712 0 -1 0\n");

        Assert.True(_inspector.IsAlive(4711));
        Assert.True(_inspector.IsAlive(4712));
    }

    [Fact]
    public void A_process_without_an_entry_exited()
    {
        Assert.False(_inspector.IsAlive(4711));
        Assert.False(_inspector.IsAlive(0));
        Assert.False(_inspector.IsAlive(-1));
    }

    [Fact]
    public void A_zombie_exited_although_its_entry_is_still_there()
    {
        // A game that ended and whose launcher has not collected it yet.
        Entry(4711, "4711 (vkcube) Z 4000 4711 4000 0 -1 4227084 0 0 0 0 12 3 0 0 20 0 1 0 123456 0 0\n");
        Entry(4712, "4712 (vkcube) X 4000 4712 4000 0 -1 0\n");

        Assert.False(_inspector.IsAlive(4711));
        Assert.False(_inspector.IsAlive(4712));
    }

    [Fact]
    public void The_state_is_read_behind_a_name_with_blanks_and_parentheses()
    {
        // comm is whatever the process calls itself: "Z) Z" must not read as a zombie.
        Assert.False(ProcFsProcessInspector.IsDefunct("4711 (My Game (x64) Z) S 1 4711 4711 0\n"));
        Assert.True(ProcFsProcessInspector.IsDefunct("4711 (My Game (x64) S) Z 1 4711 4711 0\n"));
        Assert.False(ProcFsProcessInspector.IsDefunct("4711 (Zombie) S 1\n"));
        Assert.False(ProcFsProcessInspector.IsDefunct(string.Empty));
        Assert.False(ProcFsProcessInspector.IsDefunct("4711 (truncated)"));
    }

    [Fact]
    public void A_stat_file_that_cannot_be_read_says_nothing_so_the_process_counts_as_running()
    {
        var folder = Entry(4711, "4711 (vkcube) Z 1\n");

        using (new FileStream(Path.Combine(folder, "stat"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(_inspector.IsAlive(4711));
        }

        Assert.False(_inspector.IsAlive(4711));
    }

    [Fact]
    public void The_executable_is_the_target_of_the_exe_link()
    {
        var folder = Entry(4711, "4711 (vkcube) S 1\n");
        var target = Path.Combine(_root, "games", "vkcube");

        Directory.CreateDirectory(target);
        Link(Path.Combine(folder, "exe"), target);

        Assert.Equal(target, _inspector.ExecutablePath(4711));
    }

    [Fact]
    public void Without_a_readable_link_there_is_no_executable_path()
    {
        var folder = Entry(4711, "4711 (vkcube) S 1\n");

        Assert.Null(_inspector.ExecutablePath(4711));
        Assert.Null(_inspector.ExecutablePath(4712));
        Assert.Null(_inspector.ExecutablePath(0));

        // A kernel thread has an exe entry that is no link.
        File.WriteAllText(Path.Combine(folder, "exe"), string.Empty);

        Assert.Null(_inspector.ExecutablePath(4711));
    }

    [Fact]
    public void The_mark_of_a_replaced_executable_is_not_part_of_its_path()
    {
        Assert.Equal(
            "/home/gamer/Games/vkcube",
            ProcFsProcessInspector.WithoutDeletedMark("/home/gamer/Games/vkcube (deleted)"));
        Assert.Equal("/usr/bin/vkcube", ProcFsProcessInspector.WithoutDeletedMark("/usr/bin/vkcube"));
        Assert.Null(ProcFsProcessInspector.WithoutDeletedMark(null));
        Assert.Null(ProcFsProcessInspector.WithoutDeletedMark(string.Empty));
    }
}
