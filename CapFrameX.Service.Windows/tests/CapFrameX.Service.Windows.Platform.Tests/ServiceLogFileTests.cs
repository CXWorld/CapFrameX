using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>The log file: what gets into it, what does not, and that it stays small.</summary>
public sealed class ServiceLogFileTests : IDisposable
{
    private static readonly SessionToken Token = SessionToken.Generate();

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("CfxServiceLog_");
    private readonly WindowsAppPaths _paths;

    public ServiceLogFileTests() => _paths = new WindowsAppPaths(portableRoot: _root.FullName);

    public void Dispose() => _root.Delete(recursive: true);

    private string[] Files => [.. Directory.GetFiles(_paths.LogDirectory).Select(file => Path.GetFileName(file)!).Order()];

    private void Write(Action<ILogger, ServiceLogFile> write, long size = ServiceLogFile.FileSize)
    {
        using var file = new ServiceLogFile(_paths, Token, size);
        using var services = new ServiceCollection()
            .AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(file.CreateProvider()))
            .BuildServiceProvider();

        write(services.GetRequiredService<ILoggerFactory>().CreateLogger("CapFrameX.Service.Something"), file);
    }

    [Fact]
    public void A_line_says_when_how_bad_who_and_what()
    {
        Write((logger, file) =>
        {
            logger.LogWarning(new InvalidOperationException("Broken."), "The {Thing} of {Game} failed.", "capture", "game.exe");
            file.Write(LogLevel.Information, "Ended with {no template}.");
        });

        var lines = File.ReadAllLines(Path.Combine(_paths.LogDirectory, ServiceLogFile.FileName));

        // The texts that are filled in without quotes, as 1.9's log reads.
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} \[WRN\] CapFrameX\.Service\.Something: The capture of game\.exe failed\.$", lines[0]);
        Assert.Contains("System.InvalidOperationException: Broken.", lines[1]);
        Assert.EndsWith("[INF] CapFrameX.Service: Ended with {no template}.", lines[^1]);
    }

    [Fact]
    public void The_end_of_the_log_is_there_for_a_report_while_it_is_written()
    {
        Assert.Equal("", ServiceLogFile.Tail(_paths, 1000));

        Write((_, file) =>
        {
            file.Write(LogLevel.Information, "The first line.");
            Assert.EndsWith("The first line.", ServiceLogFile.Tail(_paths, 1000).TrimEnd());

            for (var line = 0; line < 100; line++)
            {
                file.Write(LogLevel.Information, $"Line {line}.");
            }

            var tail = ServiceLogFile.Tail(_paths, 1000);
            Assert.InRange(tail.Length, 800, 1000);
            Assert.StartsWith("20", tail);
            Assert.EndsWith("Line 99.", tail.TrimEnd());
        });
    }

    [Fact]
    public void A_line_is_there_at_once_and_can_be_read_while_the_service_runs()
    {
        // What a crash leaves, and what a user attaches to a report.
        Write((logger, file) =>
        {
            logger.LogInformation("Here.");

            using var reader = new StreamReader(new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            Assert.Contains("Here.", reader.ReadToEnd());
        });
    }

    [Fact]
    public void No_token_gets_into_it_not_even_in_an_exception()
    {
        Write((logger, file) =>
        {
            logger.LogInformation("Request starting HTTP/1.1 GET http://127.0.0.1:17337/api/events?access_token={Token} - - -", Token.Value);
            logger.LogError(new HttpRequestException($"ws://127.0.0.1/api/stream?access_token={Token.Value}&a=b"), "Failed with {Header}.", Token.Value);
            logger.LogWarning("/api/events?access_token=TheOneOfTheServiceBefore");
            file.Write(LogLevel.Critical, "End.", new InvalidOperationException(Token.Value));
        });

        var text = File.ReadAllText(Path.Combine(_paths.LogDirectory, ServiceLogFile.FileName));

        Assert.DoesNotContain(Token.Value, text);
        Assert.DoesNotContain("TheOneOfTheServiceBefore", text);
        Assert.Contains("access_token=(left out)&a=b", text);
    }

    [Fact]
    public void It_stays_within_its_size_and_number()
    {
        const long size = 4096;

        Write((logger, _) =>
        {
            for (var i = 0; i < 1000; i++)
            {
                logger.LogInformation("Line {Number} of a service that runs all day.", i);
            }
        }, size);

        var files = Directory.GetFiles(_paths.LogDirectory);

        Assert.Equal(ServiceLogFile.FileCount, files.Length);
        Assert.All(files, file => Assert.InRange(new FileInfo(file).Length, 1, size + 200));
        Assert.Contains("Line 999 ", string.Concat(files.Select(File.ReadAllText)));

        // What it is in the service: 25 MB at most.
        Assert.InRange(ServiceLogFile.FileSize * ServiceLogFile.FileCount, 1, 25 * 1024 * 1024);
    }

    [Fact]
    public void The_next_start_goes_on_in_the_same_file()
    {
        Write((logger, _) => logger.LogInformation("First."));
        Write((logger, _) => logger.LogInformation("Second."));

        Assert.Equal([ServiceLogFile.FileName], Files);
        Assert.Equal(2, File.ReadAllLines(Path.Combine(_paths.LogDirectory, ServiceLogFile.FileName)).Length);
    }

    [Fact]
    public void Without_a_place_for_the_file_the_service_runs_all_the_same()
    {
        // A file is where the folder should be.
        File.WriteAllText(_paths.LogDirectory, string.Empty);

        Write((logger, file) =>
        {
            logger.LogInformation("Nobody hears this.");
            file.Write(LogLevel.Critical, "Nor this.");
        });
    }

    [Fact]
    public void In_the_background_nobody_reads_the_console()
    {
        Assert.False(ServiceConsole.IsRead(background: true));
    }
}
