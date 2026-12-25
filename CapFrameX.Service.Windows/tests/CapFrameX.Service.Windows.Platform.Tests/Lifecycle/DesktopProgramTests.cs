using CapFrameX.Service.Windows.Platform.Lifecycle;

namespace CapFrameX.Service.Windows.Platform.Tests.Lifecycle;

/// <summary>Which program the service's icon opens, and that nothing else is ever handed over.</summary>
public sealed class DesktopProgramTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Cfx Desktop & Söhne (100 %)_");
    private readonly Shell _shell = new();

    public void Dispose() => _folder.Delete(recursive: true);

    private string In(string path) => Path.Combine(_folder.FullName, path);

    private DesktopProgram Program(string serviceFolder)
    {
        Directory.CreateDirectory(serviceFolder);

        return new DesktopProgram(serviceFolder, _shell);
    }

    private void Install(params IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            File.WriteAllText(In(file), string.Empty);
        }
    }

    [Fact]
    public void It_is_the_program_in_the_folder_above_the_services()
    {
        Install(DesktopProgram.Files);

        foreach (var folder in new[] { In("service"), In("service") + Path.DirectorySeparatorChar, In("Service"), In(@"service\..\service") })
        {
            _shell.Started.Clear();
            var program = Program(folder);

            Assert.True(program.Availability.IsAvailable);
            program.Open();
            Assert.Equal([In("CapFrameX.exe")], _shell.Started);
        }
    }

    [Theory]
    [InlineData("CapFrameX.exe")]
    [InlineData("CapFrameX.dll")]
    [InlineData("libcef.dll")]
    public void Without_one_of_its_files_there_is_no_window(string missing)
    {
        // Without the browser it is CapFrameX 1.x: the same name, and it knows nothing of this service.
        Install(DesktopProgram.Files.Where(file => file != missing));
        var program = Program(In("service"));

        Assert.False(program.Availability.IsAvailable);
        Assert.Equal(program.Availability.Reason, Assert.Throws<InvalidOperationException>(program.Open).Message);
        Assert.Empty(_shell.Started);

        // Looked for anew each time: an update may have brought it.
        Install(missing);
        Assert.True(program.Availability.IsAvailable);
    }

    [Theory]
    [InlineData("net11.0-windows")]
    [InlineData("service2")]
    [InlineData(@"service\deeper")]
    public void A_service_in_another_folder_has_none(string folder)
    {
        // The desktop program looks for the service in "service" beside itself, so it would find another one.
        Install(DesktopProgram.Files);

        Assert.False(Program(In(folder)).Availability.IsAvailable);
    }

    [Fact]
    public void In_the_root_of_a_drive_there_is_nothing_above()
    {
        Assert.False(new DesktopProgram(Path.GetPathRoot(_folder.FullName)!, _shell).Availability.IsAvailable);
    }

    [Fact]
    public void What_the_Explorer_refuses_is_passed_on_and_nothing_else_is_tried()
    {
        Install(DesktopProgram.Files);
        _shell.Refuses = true;

        Assert.Equal("No Explorer.", Assert.Throws<InvalidOperationException>(Program(In("service")).Open).Message);
    }

    [Theory]
    [InlineData("CapFrameX.exe")]
    [InlineData(@"..\CapFrameX.exe")]
    [InlineData(@"C:CapFrameX.exe")]
    [InlineData(@"\CapFrameX.exe")]
    public void The_Explorer_is_only_given_a_full_path(string program) =>
        Assert.Throws<ArgumentException>(() => new DesktopExplorer().Start(program));

    private sealed class Shell : IDesktopShell
    {
        public List<string> Started { get; } = [];

        public bool Refuses { get; set; }

        public void Start(string program, string arguments = "")
        {
            if (Refuses)
            {
                throw new InvalidOperationException("No Explorer.");
            }

            Started.Add(program);
        }
    }
}
