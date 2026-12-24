using System.Diagnostics;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Windows.Platform.Lifecycle;

namespace CapFrameX.Service.Windows.Platform.Tests.Lifecycle;

/// <summary>A test of the starter as it was built; skipped where nobody has built it, since <c>dotnet build</c> cannot.</summary>
public sealed class StarterFactAttribute : FactAttribute
{
    /// <summary>Skips without the starter.</summary>
    public StarterFactAttribute() => Skip = ServiceStarterTests.Missing;
}

/// <summary>The same with several cases.</summary>
public sealed class StarterTheoryAttribute : TheoryAttribute
{
    /// <summary>Skips without the starter.</summary>
    public StarterTheoryAttribute() => Skip = ServiceStarterTests.Missing;
}

/// <summary>A test that also needs the desktop's Explorer: a build server may run without one.</summary>
public sealed class ExplorerTheoryAttribute : TheoryAttribute
{
    /// <summary>Skips without the starter or the Explorer.</summary>
    public ExplorerTheoryAttribute() => Skip = ServiceStarterTests.Missing ?? (ServiceStarterTests.GetShellWindow() == 0 ? "No Explorer runs the desktop." : null);
}

/// <summary>
/// The program the scheduled task runs, with a stand-in where the service is: what the stand-in is started with, whatever the caller's
/// variables say, and what the task hears of its end. All of it without administrator rights; no task and no variable is registered.
/// </summary>
public sealed class ServiceStarterTests : IDisposable
{
    private const string Evil = @"C:\Users\Public\evil";

    private static readonly string Repository = Find();
    private static readonly string? Built = new[] { ServiceProgramTests.Configuration, "Release" }
        .Select(configuration => Path.Combine(Repository, "native", "CapFrameX.Service.Start", "x64", configuration, ServiceTask.StarterName))
        .FirstOrDefault(File.Exists);

    /// <summary>What has to be done before these tests can run; <c>null</c> where it is.</summary>
    internal static string? Missing => Built is null
        ? "The starter is not built: msbuild CapFrameX.Service.Windows\\native\\CapFrameX.Service.Start\\CapFrameX.Service.Start.vcxproj /p:Configuration=Release /p:Platform=x64"
        : null;

    // What a program of the user could set in the registry, for everything that reads it before or in the service.
    private static readonly Dictionary<string, string> Poison = new()
    {
        ["DOTNET_STARTUP_HOOKS"] = Evil + @"\hook.dll", ["DOTNET_ADDITIONAL_DEPS"] = Evil, ["DOTNET_SHARED_STORE"] = Evil,
        ["DOTNET_ROOT"] = Evil, ["DOTNET_ROOT_X64"] = Evil,
        ["DOTNET_ENABLE_PROFILING"] = "1", ["DOTNET_PROFILER"] = "{846F5F1C-F9AE-4B07-969E-05C26BC060D8}", ["DOTNET_PROFILER_PATH"] = Evil + @"\p.dll",
        ["CORECLR_ENABLE_PROFILING"] = "1", ["CORECLR_PROFILER"] = "{846F5F1C-F9AE-4B07-969E-05C26BC060D8}", ["CORECLR_PROFILER_PATH_64"] = Evil + @"\p.dll",
        ["COR_ENABLE_PROFILING"] = "1", ["COR_PROFILER_PATH"] = Evil + @"\p.dll", ["DOTNET_GCName"] = "evil.dll", ["DOTNET_DiagnosticPorts"] = "evil",
        ["ASPNETCORE_HOSTINGSTARTUPASSEMBLIES"] = "Evil", ["ASPNETCORE_URLS"] = "http://evil:80", ["Logging__LogLevel__Default"] = "Evil",
        ["Kestrel__Endpoints__Evil__Url"] = "http://evil:81", ["CFX_HOOK_DLL"] = Evil + @"\hook.dll", ["CAPFRAMEX_SERVICE_TOKEN"] = "evil",
        ["SystemRoot"] = Evil, ["windir"] = Evil, ["SystemDrive"] = "E:evil", ["ProgramFiles"] = Evil, ["ProgramW6432"] = Evil, ["ProgramData"] = Evil,
        ["ComSpec"] = Evil + @"\cmd.exe", ["PATH"] = Evil, ["PATHEXT"] = ".EVIL", ["PSModulePath"] = Evil, ["USERPROFILE"] = Evil, ["USERNAME"] = "evil",
        ["APPDATA"] = Evil, ["LOCALAPPDATA"] = Evil, ["TEMP"] = Evil, ["TMP"] = Evil, ["__COMPAT_LAYER"] = "EVIL", ["AnythingElse"] = "evil",
    };

    // Not in the folder for temporary files: a terminal that is an app of the Store may have one of its own there, which the Explorer does not see.
    private readonly DirectoryInfo _folder =
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "Cfx & Söhne_" + Path.GetRandomFileName()));
    private readonly List<Process> _started = [];

    public ServiceStarterTests()
    {
        if (Built is null)
        {
            return;
        }

        File.Copy(Built, Starter);
        var standIn = Path.Combine(Repository, "tests", "CapFrameX.ServiceStandIn", "bin", ServiceProgramTests.Configuration, "net11.0");

        foreach (var ending in new[] { "exe", "dll", "runtimeconfig.json" })
        {
            // The program carries the name of its library in it, so its own is free.
            File.Copy(Path.Combine(standIn, "CapFrameX.ServiceStandIn." + ending), ending == "exe" ? Service : In("CapFrameX.ServiceStandIn." + ending));
        }
    }

    private string Starter => In(ServiceTask.StarterName);

    private string Service => In(ServiceTask.ProgramName);

    public void Dispose()
    {
        File.WriteAllText(In("go.txt"), string.Empty);

        foreach (var process in _started)
        {
            process.WaitForExit(10_000);
            process.Dispose();
        }

        for (var i = 0; ; i++)
        {
            try
            {
                _folder.Delete(recursive: true);

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && i < 100)
            {
                // The stand-in goes a moment after its files.
                Thread.Sleep(50);
            }
        }
    }

    private static string Find()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);

        while (!File.Exists(Path.Combine(folder!.FullName, "CapFrameX.Service.Windows.sln")))
        {
            folder = folder.Parent;
        }

        return folder.FullName;
    }

    private string In(string file) => Path.Combine(_folder.FullName, file);

    private void Tell(string what) => File.WriteAllText(In("do.txt"), what);

    private Process Start(string program, IReadOnlyDictionary<string, string>? variables = null, params string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };

        foreach (var (name, value) in variables ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        var process = Process.Start(start)!;
        _started.Add(process);

        return process;
    }

    private int Run(IReadOnlyDictionary<string, string>? variables = null, params string[] arguments)
    {
        var starter = Start(Starter, variables, arguments);
        Assert.True(starter.WaitForExit(30_000), "the starter did not end");

        return starter.ExitCode;
    }

    private Said Heard() => JsonSerializer.Deserialize<Said>(File.ReadAllText(In("said.json")))!;

    private async Task<Said> HeardAsync()
    {
        await ServiceWindowTests.Until(() => File.Exists(In("said.json")));

        return Heard();
    }

    [StarterFact]
    public void The_service_gets_the_environment_Windows_describes_and_nothing_of_the_callers()
    {
        Assert.Equal(0, Run(Poison));

        var got = new Dictionary<string, string>(Heard().Environment, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(got, variable => variable.Value.Contains("evil", StringComparison.OrdinalIgnoreCase) || variable.Key.Contains("evil", StringComparison.OrdinalIgnoreCase));

        // The user and his folders as Windows has them, and the three folders the system's own libraries are in.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var expected = SystemVariables();
        expected["USERNAME"] = Environment.UserName;
        expected["USERPROFILE"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        expected["APPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        expected["LOCALAPPDATA"] = local;
        expected["TEMP"] = expected["TMP"] = Path.Combine(local, "Temp");
        expected["PATH"] = $@"{windows}\System32;{windows};{windows}\System32\Wbem";

        Assert.Equal(expected.Keys.Order(StringComparer.OrdinalIgnoreCase), got.Keys.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        Assert.All(expected, variable => Assert.Equal(variable.Value, got[variable.Key], ignoreCase: true));
    }

    [StarterFact]
    public void Without_the_starter_all_of_it_arrives()
    {
        // Why it is there, and that the test above looks for what would be there. Not those that keep .NET from starting at all, and
        // not the one Windows takes for itself.
        var poison = Poison.Where(variable => !variable.Key.StartsWith("DOTNET_", StringComparison.Ordinal) && variable.Key is not ("SystemRoot" or "windir" or "__COMPAT_LAYER"))
            .ToDictionary();
        var service = Start(Service, poison);
        Assert.True(service.WaitForExit(30_000));

        var got = new Dictionary<string, string>(Heard().Environment, StringComparer.OrdinalIgnoreCase);
        Assert.All(poison, variable => Assert.Equal(variable.Value, got[variable.Key]));
    }

    /// <summary>
    /// The Explorer of this desktop starts it, as it starts the program with the window: the starter plays that here, since it shows none. Not in a
    /// folder with a semicolon: .NET runs nothing there, so no service either.
    /// </summary>
    [ExplorerTheory]
    [InlineData("plain")]
    [InlineData("Cfx & Söhne")]
    [InlineData("a, b")]
    [InlineData("100 %temp% %")]
    [InlineData("(x) 'y' ^z")]
    [InlineData("!#~{}[]=")]
    [InlineData("日本語 ёжик 🎮")]
    [InlineData("-x \u2013 .y")]
    public async Task The_desktops_Explorer_starts_a_program_wherever_it_lies(string folder)
    {
        var place = _folder.CreateSubdirectory(folder);

        foreach (var file in _folder.GetFiles())
        {
            file.CopyTo(Path.Combine(place.FullName, file.Name));
        }

        var program = Path.Combine(place.FullName, DesktopProgram.Files[0]);
        File.Copy(Starter, program);
        File.WriteAllText(Path.Combine(place.FullName, "do.txt"), "wait");

        new DesktopExplorer().Start(program);

        var words = Path.Combine(place.FullName, "said.json");
        await ServiceWindowTests.Until(() => File.Exists(words));
        using var service = Process.GetProcessById(JsonSerializer.Deserialize<Said>(File.ReadAllText(words))!.Pid);

        try
        {
            using var started = Process.GetProcessById(ParentOf(service));
            using var explorer = Process.GetProcessById(ParentOf(started));

            // Not this process, whose rights it would have.
            Assert.Equal(program, started.MainModule!.FileName);
            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), explorer.MainModule!.FileName, ignoreCase: true);
            Assert.NotEqual(Environment.ProcessId, explorer.Id);
        }
        finally
        {
            File.WriteAllText(Path.Combine(place.FullName, "go.txt"), string.Empty);
            service.WaitForExit(10_000);
        }
    }

    private static int ParentOf(Process process)
    {
        var information = new nint[6];
        Assert.Equal(0, NtQueryInformationProcess(process.Handle, 0, information, information.Length * nint.Size, out _));

        return (int)information[5];
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int what, [Out] nint[] information, int size, out int written);

    [DllImport("user32.dll")]
    internal static extern nint GetShellWindow();

    [StarterFact]
    public void A_variable_does_not_say_where_the_runtime_is()
    {
        // The .NET host takes the folder and loads what is in it, before any setting of the program is read. This one is empty.
        var nowhere = new Dictionary<string, string> { ["DOTNET_ROOT"] = _folder.CreateSubdirectory("runtime").FullName, ["DOTNET_ROOT_X64"] = In("runtime") };

        var direct = Start(Service, nowhere);
        Assert.True(direct.WaitForExit(30_000));
        Assert.NotEqual(0, direct.ExitCode);
        Assert.False(File.Exists(In("said.json")));

        Assert.Equal(0, Run(nowhere));
        Assert.True(File.Exists(In("said.json")));
    }

    [StarterTheory]
    [InlineData("17400", "17400")]
    [InlineData("1", "1")]
    [InlineData("65535", "65535")]
    [InlineData("00080", "80")]
    [InlineData("0", null)]
    [InlineData("65536", null)]
    [InlineData("174000", null)]
    [InlineData("-1", null)]
    [InlineData(" 80", null)]
    [InlineData("0x50", null)]
    [InlineData("80;C:", null)]
    [InlineData("\u0661\u0662", null)] // digits, but not ours
    public void The_port_comes_through_as_a_number_or_not_at_all(string asked, string? given)
    {
        Assert.Equal(0, Run(new Dictionary<string, string> { ["CAPFRAMEX_SERVICE_PORT"] = asked }));

        Assert.Equal(given, Heard().Environment.GetValueOrDefault("CAPFRAMEX_SERVICE_PORT"));
    }

    [StarterFact]
    public void It_takes_no_orders()
    {
        Assert.Equal(0, Run(null, Evil + @"\evil.exe", "--register-task", "--no-tray-icon"));

        var said = Heard();
        Assert.Equal([ServiceSwitches.BackgroundSwitch], said.Arguments);

        // Its own folder and not the one it was started in; and no window, although the stand-in is a console application.
        Assert.Equal(_folder.FullName, Path.TrimEndingDirectorySeparator(said.Folder));
        Assert.False(said.HasWindow);
    }

    [StarterTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(259)] // STILL_ACTIVE, which a program that asks too early takes for "not ended"
    [InlineData(unchecked((int)0xE0434352))] // a .NET program that crashed
    public void It_ends_with_what_the_service_ended_with(int code)
    {
        Tell($"exit {code}");

        Assert.Equal(code, Run());
    }

    [StarterFact]
    public void Where_the_service_never_ran_it_says_so_in_numbers_of_its_own()
    {
        File.Delete(Service);
        Assert.Equal(ServiceExitCode.StarterFoundNoService, Run());

        Directory.CreateDirectory(Service);
        Assert.Equal(ServiceExitCode.StarterFoundNoService, Run());
        Directory.Delete(Service);

        File.WriteAllText(Service, "This is no program.");
        Assert.Equal(ServiceExitCode.StarterCouldNotStart, Run());
        File.Delete(Service);

        // The service's real program, which demands administrator rights. It is alone here, so that it would not get far with them either.
        if (!new WindowsPrivilegeInfo().IsElevated)
        {
            File.Copy(Path.ChangeExtension(ServiceProgramTests.Program, ".exe"), Service);
            Assert.Equal(ServiceExitCode.StarterNotElevated, Run());
        }
    }

    [Fact]
    public void No_number_means_two_things()
    {
        var codes = typeof(ServiceExitCode).GetFields(BindingFlags.Public | BindingFlags.Static).Select(field => (int)field.GetValue(null)!).ToArray();

        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    [StarterFact]
    public async Task The_service_goes_on_when_the_starter_is_ended_and_holds_nothing_of_the_callers()
    {
        Tell("wait");
        var file = In("held.txt");
        Process starter;

        // Open for whoever is started, as a careless caller leaves it.
        using (new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.Inheritable))
        {
            starter = Start(Starter);
            await HeardAsync();
        }

        // The starter has it, since it was given.
        Assert.Throws<IOException>(() => File.Delete(file));
        Assert.False(starter.HasExited);

        starter.Kill();
        starter.WaitForExit();

        // The service does not, and is still there.
        File.Delete(file);
        await Task.Delay(300);
        Assert.False(File.Exists(In("ended.json")));

        File.WriteAllText(In("go.txt"), string.Empty);
        await ServiceWindowTests.Until(() => File.Exists(In("ended.json")));
    }

    [StarterTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_starts_the_service_out_of_the_job_the_task_is_in_where_that_is_allowed(bool allowed)
    {
        // The Task Scheduler's job. What it allows is up to Windows.
        Tell("wait");
        var job = CreateJobObject(0, null);
        var limits = new JobLimits { Flags = JobKillOnClose | (allowed ? JobBreakawayAllowed : 0) };
        Assert.True(SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<JobLimits>()));

        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        Assert.True(CreateProcess(Starter, null, 0, 0, false, CreateSuspended, 0, null, ref startup, out var starter));
        Assert.True(AssignProcessToJobObject(job, starter.Process));
        ResumeThread(starter.Thread);
        CloseHandle(starter.Thread);

        var service = Process.GetProcessById((await HeardAsync()).Pid);
        _started.Add(service);
        Assert.True(IsProcessInJob(service.SafeHandle.DangerousGetHandle(), job, out var inside));
        Assert.Equal(!allowed, inside);

        // Whoever ends the job ends the starter with it, and the service only where it could not leave.
        CloseHandle(job);
        Assert.Equal(0u, WaitForSingleObject(starter.Process, 10_000));
        CloseHandle(starter.Process);
        await Task.Delay(300);
        service.Refresh();
        Assert.Equal(!allowed, service.HasExited);
    }

    [StarterFact]
    public void It_is_no_door_itself()
    {
        using var file = File.OpenRead(Built!);
        using var program = new PEReader(file);
        var header = program.PEHeaders.PEHeader!;

        // No console, no runtime to put beside it, and every import from the system's folder.
        Assert.Equal(Subsystem.WindowsGui, header.Subsystem);
        Assert.Equal(["ADVAPI32.dll", "KERNEL32.dll", "USERENV.dll"], Imports(program).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(0x800, program.GetSectionData(header.LoadConfigTableDirectory.RelativeVirtualAddress).GetReader(78, 2).ReadUInt16());

        Assert.True(header.DllCharacteristics.HasFlag(DllCharacteristics.DynamicBase | DllCharacteristics.HighEntropyVirtualAddressSpace | DllCharacteristics.NxCompatible));
        Assert.True(((int)header.DllCharacteristics & 0x4000) != 0, "without control flow guard");

        // It asks for no rights itself, and names no folder of the PC it was built on.
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(Built!));
        Assert.Contains("level=\"asInvoker\"", text);
        Assert.DoesNotContain(@":\Users\", text, StringComparison.OrdinalIgnoreCase);
    }

    [StarterFact]
    public void It_is_shipped_beside_the_service_in_the_same_version()
    {
        var shipped = Path.Combine(Path.GetDirectoryName(ServiceProgramTests.Program)!, ServiceTask.StarterName);
        var (starter, service) = (FileVersionInfo.GetVersionInfo(shipped), FileVersionInfo.GetVersionInfo(Path.ChangeExtension(ServiceProgramTests.Program, ".exe")));

        Assert.Equal(service.FileVersion, starter.FileVersion);
        Assert.Equal(File.ReadAllBytes(Built!), File.ReadAllBytes(shipped));
    }

    private static IEnumerable<string> Imports(PEReader program)
    {
        var table = program.GetSectionData(program.PEHeaders.PEHeader!.ImportTableDirectory.RelativeVirtualAddress).GetReader();

        while (true)
        {
            table.Offset += 12;
            var name = table.ReadInt32();
            table.Offset += 4;

            if (name == 0)
            {
                yield break;
            }

            var letters = program.GetSectionData(name).GetReader();
            var text = new StringBuilder();

            for (var letter = letters.ReadByte(); letter != 0; letter = letters.ReadByte())
            {
                text.Append((char)letter);
            }

            yield return text.ToString();
        }
    }

    /// <summary>The variables only administrators can set, as Windows puts them together.</summary>
    private static Dictionary<string, string> SystemVariables()
    {
        Assert.True(CreateEnvironmentBlock(out var block, 0, false));
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var entry = block; Marshal.PtrToStringUni(entry) is { Length: > 0 } text; entry += (text.Length + 1) * 2)
        {
            var end = text.IndexOf('=', 1);
            variables[text[..end]] = text[(end + 1)..];
        }

        DestroyEnvironmentBlock(block);

        return variables;
    }

    private sealed record Said(int Pid, string[] Arguments, string Folder, bool HasWindow, Dictionary<string, string> Environment);

    private const uint CreateSuspended = 0x4;
    private const uint JobKillOnClose = 0x2000;
    private const uint JobBreakawayAllowed = 0x800;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet;
        public nuint MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("userenv.dll")]
    private static extern bool CreateEnvironmentBlock(out nint block, nint token, bool inherit);

    [DllImport("userenv.dll")]
    private static extern bool DestroyEnvironmentBlock(nint block);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateJobObject(nint security, string? name);

    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(nint job, int kind, ref JobLimits limits, int size);

    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll")]
    private static extern bool IsProcessInJob(nint process, nint job, out bool inside);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(
        string program, string? commandLine, nint processSecurity, nint threadSecurity, bool inherit, uint flags, nint environment, string? folder,
        ref StartupInfo startup, out ProcessInformation process);

    [DllImport("kernel32.dll")]
    private static extern uint ResumeThread(nint thread);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
