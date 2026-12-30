using CapFrameX.Service.Windows.Platform.Lifecycle;

namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>What Windows' event log says about the end of a program.</summary>
public sealed class WindowsCrashTests
{
    private const string Program = @"C:\Program Files\CapFrameX\CapFrameX.Service.Windows.exe";
    private const string Name = "CapFrameX.Service.Windows.exe";

    private static readonly DateTimeOffset At = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    private static (int, DateTimeOffset, IReadOnlyList<string>) OfWindows(DateTimeOffset at, string program = Program) =>
        (1000, at, [Path.GetFileName(program), "2.0.1.7", "65a0", "nvapi64.dll", "32.0.15.9000", "65a1", "c0000005", "0000000000012345", "6700", "134428310358220408", program, "x"]);

    private static (int, DateTimeOffset, IReadOnlyList<string>) OfRuntime(DateTimeOffset at, string program = Program) =>
        (1026, at, [$"Application: {Path.GetFileName(program)}\nCoreCLR Version: 11.0\nException Info: System.AccessViolationException: x\n   at A.B()\n"]);

    [Fact]
    public void Windows_names_the_module_and_the_runtime_the_stack()
    {
        var crash = WindowsCrash.Among(Program, [OfWindows(At.AddSeconds(2)), OfRuntime(At), OfWindows(At.AddHours(-1))])!;

        Assert.Equal((At.AddSeconds(2), new Version(2, 0, 1, 7)), (crash.At, crash.Version));
        Assert.StartsWith("Error c0000005 in nvapi64.dll 32.0.15.9000 at 0000000000012345, as Windows says.\nApplication: " + Name, crash.Error);
        Assert.EndsWith("at A.B()", crash.Error);
        Assert.DoesNotContain("Program Files", crash.Error);
    }

    [Fact]
    public void One_of_them_is_enough_and_two_that_are_far_apart_are_two_ends()
    {
        Assert.StartsWith("Error c0000005", WindowsCrash.Among(Program, [OfWindows(At)])!.Error);
        Assert.StartsWith("Application: ", WindowsCrash.Among(Program, [OfRuntime(At)])!.Error);
        Assert.StartsWith("Application: ", WindowsCrash.Among(Program, [OfRuntime(At), OfWindows(At.AddHours(-1))])!.Error);
        Assert.DoesNotContain("Application: ", WindowsCrash.Among(Program, [OfWindows(At), OfRuntime(At.AddHours(-1))])!.Error);
    }

    [Fact]
    public void The_window_is_not_that_of_CapFrameX_1_which_had_the_same_name_in_the_same_place()
    {
        const string Window = @"C:\Program Files\CapFrameX\CapFrameX.exe";
        var second = new Version(2, 0);
        (int, DateTimeOffset, IReadOnlyList<string>) Of(DateTimeOffset at, string version) =>
            (1000, at, ["CapFrameX.exe", version, "65a0", "libcef.dll", "160.1.0.0", "65a1", "80000003", "0000000000012345", "6700", "1", Window, "x"]);

        Assert.Null(WindowsCrash.AmongNative(Window, [Of(At, "1.9.4.2")], At.AddDays(-1), second));
        Assert.Equal(At.AddHours(-1), WindowsCrash.AmongNative(Window, [Of(At, "1.9.4.2"), Of(At.AddHours(-1), "2.0.1.7")], At.AddDays(-1), second)!.At);
        Assert.Null(WindowsCrash.AmongNative(Window, [Of(At, "2.0.1.7")], At, second));

        // Beside the service, one folder up; a service that lies elsewhere has no window.
        var paths = new WindowsAppPaths();
        Assert.Null(new WindowsDesktopCrashes(@"C:\NoSuchFolder-3f1c\service", paths).After(DateTimeOffset.UtcNow.AddDays(-2)));
        Assert.Null(new WindowsDesktopCrashes(@"C:\NoSuchFolder-3f1c", paths).After(DateTimeOffset.UtcNow.AddDays(-2)));
    }

    [Fact]
    public void Another_program_is_not_this_one()
    {
        Assert.Null(WindowsCrash.Among(Program, [OfWindows(At, @"C:\Program Files\CapFrameX\CapFrameX.exe"), OfRuntime(At, "CapFrameX.exe")]));

        // Nor is another copy of it.
        Assert.Null(WindowsCrash.Among(Program, [OfWindows(At, @"D:\Portable\" + Name)]));
        Assert.Null(WindowsCrash.Among(Program, [(1023, At, [$"Description: A .NET application failed.\nApplication: {Name}\nPath: D:\\Portable\\{Name}\nMessage: x"])]));
        Assert.NotNull(WindowsCrash.Among(Program, [(1023, At, [$"Description: A .NET application failed.\nApplication: {Name}\nPath: {Program}\nMessage: x"])]));
        Assert.Null(WindowsCrash.Among(Program, [(1000, At, ["short"])]));
        Assert.Null(WindowsCrash.Among(Program, []));

        // And the event log of this PC can be asked.
        Assert.Null(WindowsCrash.Find(@"C:\NoSuchProgram-3f1c.exe", DateTimeOffset.UtcNow.AddDays(-2)));
    }
}
