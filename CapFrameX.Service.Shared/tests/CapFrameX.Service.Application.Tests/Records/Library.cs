using System.Collections.Concurrent;
using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CapFrameX.Service.Application.Tests.Records;

/// <summary>
/// A library as a host puts it together, over real folders and a real database: what the scan, the import and the user's edits do to it
/// one after the other, and at the same time.
/// </summary>
internal sealed class Library : IAsyncDisposable, IAppPaths, ILegacyCaptureLocator
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-library-" + Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;

    private Library(Action<IServiceCollection>? configure)
    {
        Directory.CreateDirectory(CaptureDirectory);
        Directory.CreateDirectory(Elsewhere);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAppPaths>(this);
        services.AddSingleton<ILegacyCaptureLocator>(this);
        services.AddSingleton<IBridgeEventPublisher>(Events);
        services.AddSingleton<IFileTrash>(Trash);
        services.AddCapFrameXDatabase(this);
        services.AddCapFrameXRecordIndex(this);
        services.AddCapFrameXAnalysis();
        services.AddCapFrameXAggregation();
        services.Replace(ServiceDescriptor.Singleton(new RecordIndexOptions
        {
            CaptureDirectory = CaptureDirectory,
            PathComparer = PathComparer,
            SettleDelay = TimeSpan.FromMilliseconds(50),
        }));
        configure?.Invoke(services);

        _provider = services.BuildServiceProvider();
    }

    public string ConfigurationDirectory => Path.Combine(_root, "Configuration");

    public string DataDirectory => _root;

    public string CaptureDirectory => Path.Combine(_root, "Captures");

    public string LogDirectory => Path.Combine(_root, "Logs");

    public string RuntimeDirectory => Path.Combine(_root, "run");

    public bool IsPortable => true;

    public StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>A folder nobody watches.</summary>
    public string Elsewhere => Path.Combine(_root, "Elsewhere");

    /// <summary>Where an earlier CapFrameX is said to have kept captures.</summary>
    public List<LegacyCaptureFolder> Earlier { get; } = [];

    public Publisher Events { get; } = new();

    public Bin Trash { get; } = new();

    public IServiceProvider Services => _provider;

    public RecordImportJob Job => _provider.GetRequiredService<RecordImportJob>();

    public SettingsStore Settings => _provider.GetRequiredService<SettingsStore>();

    public static async Task<Library> CreateAsync(Action<IServiceCollection>? configure = null)
    {
        var library = new Library(configure);

        await library.WithAsync<CapFrameXDbContext, bool>(async context =>
        {
            await context.Database.MigrateAsync();

            return true;
        });

        return library;
    }

    public IReadOnlyList<LegacyCaptureFolder> Locate() => [.. Earlier];

    /// <summary>One thing out of a scope of its own, as a request gets it.</summary>
    public async Task<TResult> WithAsync<TService, TResult>(Func<TService, Task<TResult>> work)
        where TService : notnull
    {
        await using var scope = _provider.CreateAsyncScope();

        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public Task<RecordIndexResult> ScanAsync() => WithAsync<RecordIndex, RecordIndexResult>(index => index.ScanAsync());

    public Task<RecordImportOutcome> ImportAsync(string path) =>
        WithAsync<RecordImporter, RecordImportOutcome>(importer => importer.ImportFileAsync(path));

    public Task<IReadOnlyList<ImportSource>> SourcesAsync() =>
        WithAsync<ImportSources, IReadOnlyList<ImportSource>>(sources => sources.FindAsync());

    /// <summary>Every record with its runs, in the order of the names of their files.</summary>
    public Task<List<Session>> RecordsAsync() =>
        WithAsync<CapFrameXDbContext, List<Session>>(async context =>
            [.. (await context.Sessions.AsNoTracking().Include(record => record.Runs).ToListAsync())
                .OrderBy(record => Path.GetFileName(record.SourceFilePath ?? record.ImportedFrom), StringComparer.Ordinal)]);

    public async Task<Session> TheRecordAsync() => Assert.Single(await RecordsAsync());

    /// <summary>Writes a capture file and says where.</summary>
    public string Write(string name, string? content = null, string? folder = null)
    {
        var path = Path.Combine(folder ?? CaptureDirectory, name + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content ?? CaptureFixture.Capture(name));

        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();

        try
        {
            // A pooled connection keeps the database open, and the folder with it.
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder that outlives the run is not a test failure.
        }
    }

    internal sealed class Publisher : IBridgeEventPublisher
    {
        private readonly ConcurrentQueue<(string Type, object Payload)> _published = new();

        public IReadOnlyList<T> Of<T>() => [.. _published.Select(sent => sent.Payload).OfType<T>()];

        public void Publish(string type, object payload, int version = 1) => _published.Enqueue((type, payload));
    }

    /// <summary>A trash that remembers what a file held when it came.</summary>
    internal sealed class Bin : IFileTrash
    {
        public Dictionary<string, string> Moved { get; } = [];

        public bool Refuses { get; set; }

        public bool IsSupported => true;

        public Task<TrashResult> MoveAsync(string path, CancellationToken cancellationToken = default)
        {
            if (Refuses)
            {
                return Task.FromResult(new TrashResult(TrashOutcome.Failed, "refused"));
            }

            if (!File.Exists(path))
            {
                return Task.FromResult(new TrashResult(TrashOutcome.NotFound));
            }

            Moved[path] = File.ReadAllText(path);
            File.Delete(path);

            return Task.FromResult(new TrashResult(TrashOutcome.MovedToTrash));
        }
    }
}
