using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Data.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Data.Tests;

/// <summary>
/// The copy of the database the service makes before an update changes its form. The captures are in the database and nowhere else: whatever goes
/// wrong, they are in one of the two, and the user hears in which.
/// </summary>
public sealed class DatabaseCopyTests : IDisposable
{
    private const string BeforeTwoSteps = "20261208192316_AddComparisonSets";
    private const string BeforeOneStep = "20261225081032_HoldCaptures";

    private readonly string _root = Directory.CreateTempSubdirectory("cfx-db-copy-").FullName;
    private readonly Clock _clock = new() { Now = DateTimeOffset.UtcNow };
    private readonly Lines _log = new();
    private readonly Paths _paths;

    public DatabaseCopyTests() => _paths = new Paths(_root);

    private string Database => Path.Combine(_root, CapFrameXDatabaseExtensions.FileName);

    private string[] Copies => [.. Directory.GetFiles(_root, "capframex-copy-*").Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal)];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task None_is_made_where_there_is_nothing_to_lose()
    {
        // A first start, a second one with nothing to change, and an older database nobody has put anything into.
        await StartAsync();
        await StartAsync();
        Assert.Empty(Copies);

        await ToAsync(BeforeTwoSteps);
        await StartAsync();

        Assert.Empty(Copies);
        Assert.Empty(await PendingAsync());
    }

    [Fact]
    public async Task What_was_in_the_database_is_in_the_copy_in_the_form_it_had()
    {
        await OlderAsync(BeforeTwoSteps, "one", "two");
        await SqlAsync("PRAGMA user_version = 20105007");
        var before = await ContentAsync(Database);

        await StartAsync();

        var date = _clock.GetLocalNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal([$"capframex-copy-2.1.5.7-{date}.db"], Copies);
        Assert.Equal(before, await ContentAsync(Path.Combine(_root, Copies[0])));
        Assert.Equal([Path.Combine(_root, Copies[0]), Database], Directory.GetFiles(_root).Order(StringComparer.Ordinal));
        Assert.Empty(await PendingAsync());
        Assert.Equal(["one", "two"], await SuitesAsync());
        Assert.Contains(Path.Combine(_root, Copies[0]), string.Join('\n', _log.Said));

        // The database says whose it is now, for the name of the next one.
        Assert.Equal(DatabaseStamp.Current, DatabaseStamp.Read(Database)?.Version);
        Assert.Equal(DatabaseKind.Ordinary, DatabaseStamp.Read(Database)?.Kind);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(File.GetUnixFileMode(Database), File.GetUnixFileMode(Path.Combine(_root, Copies[0])));
        }
    }

    [Fact]
    public async Task The_copy_may_be_read_by_nobody_who_may_not_read_the_database()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await OlderAsync(BeforeOneStep, "one");
        File.SetUnixFileMode(Database, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        await StartAsync();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_root, Assert.Single(Copies))));
    }

    [Fact]
    public async Task What_is_only_in_the_log_beside_the_database_is_copied_too()
    {
        await OlderAsync(BeforeOneStep, "one");

        // Another connection keeps the log from being taken over, as a service does that was killed.
        await using var open = new SqliteConnection($"Data Source={Database};Pooling=False");
        await open.OpenAsync();
        Run(open, "PRAGMA wal_autocheckpoint = 0");
        Run(open, $"INSERT INTO Suites (Id, Name, Type, CreatedAt, UpdatedAt) VALUES ('{Guid.NewGuid()}', 'late', 0, '2026-12-25', '2026-12-25')");
        Assert.True(new FileInfo(Database + "-wal").Length > 0);
        File.Copy(Database, Path.Combine(_root, "the file alone"));
        Assert.Equal(["one"], await SuitesAsync("the file alone"));

        await StartAsync();

        Assert.Equal(["late", "one"], await SuitesAsync(Assert.Single(Copies)));
        Assert.Equal(["late", "one"], await SuitesAsync());
    }

    [Fact]
    public async Task Without_room_for_it_nothing_is_changed_and_the_window_hears_how_much_it_takes()
    {
        await OlderAsync(BeforeTwoSteps, "one");
        var before = File.ReadAllBytes(Database);

        var said = await Assert.ThrowsAsync<DatabaseUnusableException>(() => StartAsync(free: 5 << 20));

        Assert.Equal(ServiceExitCode.DatabaseNotCopied, said.ExitCode);
        Assert.Contains("That needs 33 MB on its drive, and 5 MB are free.", said.Message);
        Assert.Contains($"'{Database}'", said.Message);
        Assert.Equal("needs 33", Progress());
        Assert.Equal(before, File.ReadAllBytes(Database));
        Assert.Empty(Copies);

        // With so much it works.
        await StartAsync(free: 33 << 20);
        Assert.Single(Copies);
        Assert.Null(Progress());
    }

    [Fact]
    public async Task A_drive_that_is_full_in_the_middle_is_an_error_and_no_shorter_copy()
    {
        await OlderAsync(BeforeOneStep);
        await SqlAsync("CREATE TABLE Big (Data BLOB)", "INSERT INTO Big VALUES (zeroblob(20000000))");
        await using var source = new SqliteConnection($"Data Source={Database};Pooling=False");
        await using var target = new SqliteConnection($"Data Source={Path.Combine(_root, "target")};Pooling=False");
        await source.OpenAsync();
        await target.OpenAsync();
        Run(target, "PRAGMA max_page_count = 2000");
        var told = new List<int>();

        using var end = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var said = Assert.Throws<SqliteException>(() => DatabaseCopies.Copy(source, target, told.Add, end.Token));

        Assert.Equal(13, said.SqliteErrorCode);
        Assert.NotEmpty(told);
        Assert.DoesNotContain(100, told);
    }

    [Theory]
    [InlineData("DELETE FROM Suites WHERE Name = 'two'")]
    [InlineData("DROP TABLE CaptureFiles")]
    public async Task One_with_less_in_it_is_none(string missing)
    {
        await OlderAsync(BeforeOneStep, "one", "two");
        var other = Path.Combine(_root, "other");
        File.Copy(Database, other);
        await using var source = new SqliteConnection($"Data Source={Database};Pooling=False");
        await using var target = new SqliteConnection($"Data Source={other};Pooling=False");
        await source.OpenAsync();
        await target.OpenAsync();
        DatabaseCopies.RequireTheSame(source, target);

        Run(target, missing);

        Assert.Throws<IOException>(() => DatabaseCopies.RequireTheSame(source, target));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-journal")]
    public async Task Where_it_cannot_be_written_nothing_is_changed(string which)
    {
        await OlderAsync(BeforeTwoSteps, "one");
        var before = File.ReadAllBytes(Database);
        var name = $"capframex-copy-{_clock.GetLocalNow():yyyy-MM-dd}.db.tmp{which}";
        Directory.CreateDirectory(Path.Combine(_root, name));

        var said = await Assert.ThrowsAsync<DatabaseUnusableException>(() => StartAsync());

        Assert.Equal(ServiceExitCode.DatabaseNotCopied, said.ExitCode);
        Assert.Contains("The database was left as it is.", said.Message);
        Assert.Equal(before, File.ReadAllBytes(Database));
        Assert.Equal([Database], Directory.GetFiles(_root));
    }

    [Fact]
    public async Task One_that_broke_off_is_cleared_away_and_not_taken_for_one()
    {
        await OlderAsync(BeforeTwoSteps, "one");
        string[] left = ["capframex-copy-2.0.0.0-2026-12-20.db.tmp", "capframex-copy-2.0.0.0-2026-12-20.db.tmp-journal", "capframex-copy-2026-12-20-2.db.tmp-wal"];
        string[] ofTheUser = ["capframex-copy-mine.db.tmp", "capframex-copy-2026-12-20.db", "capframex-copy-2026-12-20.db.tmp.bak", "capframex-copy-old.db"];

        foreach (var file in left.Concat(ofTheUser))
        {
            File.WriteAllText(Path.Combine(_root, file), "something");
        }

        await StartAsync();

        Assert.Equal(ofTheUser.Order(StringComparer.Ordinal), Copies.Where(file => File.ReadAllBytes(Path.Combine(_root, file)).Length < 100));
        Assert.Single(Copies.Except(ofTheUser));
    }

    [Fact]
    public async Task A_service_that_has_to_end_in_the_middle_leaves_no_part_and_changes_nothing()
    {
        await OlderAsync(BeforeTwoSteps, "one");
        await SqlAsync("CREATE TABLE Big (Data BLOB)", "INSERT INTO Big VALUES (zeroblob(20000000))");
        using var end = new CancellationTokenSource();
        var told = new List<string>();
        _paths.Asked = () =>
        {
            if (Progress() is { } word)
            {
                told.Add(word);
                end.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StartAsync(cancellationToken: end.Token));

        Assert.StartsWith("copying ", told[0]);
        Assert.Empty(Copies);
        Assert.Equal(2, (await PendingAsync()).Count());

        await StartAsync();
        Assert.Empty(await PendingAsync());
        Assert.Single(Copies);
    }

    [Fact]
    public async Task When_the_second_of_two_steps_fails_the_copy_from_before_both_stays_and_is_named()
    {
        await OlderAsync(BeforeTwoSteps, "one");

        // The second step gives a column this name.
        await SqlAsync("ALTER TABLE SessionRuns ADD COLUMN CaptureData TEXT", "PRAGMA user_version = 20000000");
        var before = await ContentAsync(Database);

        var said = await Assert.ThrowsAsync<DatabaseUnusableException>(() => StartAsync());

        var copy = Path.Combine(_root, Assert.Single(Copies));
        Assert.Equal(ServiceExitCode.DatabaseNotChanged, said.ExitCode);
        Assert.Contains("1 of 2 steps are through", said.Message);
        Assert.Contains($"'{copy}'", said.Message);
        Assert.Contains("'capframex.db-wal'", said.Message);
        Assert.Contains("Then install CapFrameX 2.0.0.0.", said.Message);
        Assert.Single(await PendingAsync());
        Assert.Equal(before, await ContentAsync(copy));

        // Further starts do not put one of the state in between in its place.
        var bytes = File.ReadAllBytes(copy);
        _clock.Now += TimeSpan.FromDays(20);
        await Assert.ThrowsAsync<DatabaseUnusableException>(() => StartAsync());
        Assert.Equal([Path.GetFileName(copy)], Copies);
        Assert.Equal(bytes, File.ReadAllBytes(copy));

        // An update that can do it goes on from there.
        await SqlAsync("ALTER TABLE SessionRuns DROP COLUMN CaptureData");
        await StartAsync();
        Assert.Empty(await PendingAsync());
        Assert.Equal([Path.GetFileName(copy)], Copies);
        Assert.Equal(before, await ContentAsync(copy));
        Assert.Equal(["one"], await SuitesAsync());
    }

    [Fact]
    public async Task When_not_even_the_first_step_is_through_the_next_start_copies_what_has_come_since()
    {
        await OlderAsync(BeforeOneStep, "one");
        await SqlAsync("ALTER TABLE SessionRuns ADD COLUMN CaptureData TEXT");
        await Assert.ThrowsAsync<DatabaseUnusableException>(() => StartAsync());

        // The user goes back to the version from before, for which the database is still right.
        await SqlAsync("ALTER TABLE SessionRuns DROP COLUMN CaptureData", Suite("since"));
        _clock.Now += TimeSpan.FromDays(3);
        await StartAsync();

        Assert.Equal(["one", "since"], await SuitesAsync(Assert.Single(Copies)));
    }

    [Fact]
    public async Task The_next_update_has_a_copy_of_its_own_and_there_is_one_at_most()
    {
        await OlderAsync(BeforeTwoSteps, "one");
        await StartAsync();
        var first = Assert.Single(Copies);

        await SqlAsync(Suite("since"));
        await ToAsync(BeforeOneStep);
        _clock.Now += TimeSpan.FromDays(3);
        await StartAsync();

        Assert.NotEqual(first, Assert.Single(Copies));
        Assert.Equal(["one", "since"], await SuitesAsync(Copies[0]));
    }

    [Fact]
    public async Task One_of_the_same_day_is_replaced_and_a_file_of_the_user_is_not()
    {
        var name = $"capframex-copy-{_clock.GetLocalNow():yyyy-MM-dd}";
        File.WriteAllText(Path.Combine(_root, name + ".db"), "of the user");
        await OlderAsync(BeforeOneStep, "one");
        await StartAsync();
        Assert.Equal([$"{name}-2.db", $"{name}.db"], Copies);

        await SqlAsync(Suite("since"), "PRAGMA user_version = 0");
        await ToAsync(BeforeOneStep);
        await StartAsync();

        Assert.Equal([$"{name}-2.db", $"{name}.db"], Copies);
        Assert.Equal("of the user", File.ReadAllText(Path.Combine(_root, name + ".db")));
        Assert.Equal(["one", "since"], await SuitesAsync($"{name}-2.db"));
    }

    [Fact]
    public async Task A_database_the_user_put_aside_under_such_a_name_is_his()
    {
        await OlderAsync(BeforeOneStep, "his");
        var names = new[] { $"capframex-copy-{_clock.GetLocalNow():yyyy-MM-dd}.db", "capframex-copy-2020-01-01.db" };

        foreach (var name in names)
        {
            File.Copy(Database, Path.Combine(_root, name));
        }

        // Neither replaced nor removed by the next copy, and not when that has done its duty.
        await SqlAsync(Suite("since"));
        await StartAsync();
        Assert.Equal(3, Copies.Length);
        _clock.Now += TimeSpan.FromDays(30);
        await StartAsync();

        Assert.Equal(names.Order(StringComparer.Ordinal), Copies);
        Assert.All(names, name => Assert.Equal(["his"], SuitesAsync(name).Result));
    }

    [Fact]
    public async Task It_goes_when_the_database_has_proved_itself()
    {
        await OlderAsync(BeforeOneStep, "one");
        await StartAsync();
        File.WriteAllText(Path.Combine(_root, "capframex-copy-2020-01-01.db"), "of the user");
        var copy = Assert.Single(Copies, file => file != "capframex-copy-2020-01-01.db");

        _clock.Now += DatabaseMigrationService.Proof - TimeSpan.FromHours(1);
        await StartAsync();
        Assert.Contains(copy, Copies);

        _clock.Now += TimeSpan.FromHours(2);
        await StartAsync();
        Assert.Equal(["capframex-copy-2020-01-01.db"], Copies);
        Assert.Equal(["one"], await SuitesAsync());
    }

    [Fact]
    public async Task It_stays_where_the_database_is_damaged_by_then()
    {
        await OlderAsync(BeforeOneStep, [.. Enumerable.Range(0, 2000).Select(number => $"suite {number}")]);
        await StartAsync();
        SqliteConnection.ClearAllPools();

        // In the middle of what the tables hold, where no start looks.
        using (var file = File.OpenWrite(Database))
        {
            file.Position = file.Length / 2 / 4096 * 4096;
            file.Write(new byte[4096]);
        }

        _clock.Now += TimeSpan.FromDays(30);
        await StartAsync();

        Assert.Equal(2000, (await SuitesAsync(Assert.Single(Copies))).Count);
        Assert.Contains(_log.Said, line => line.StartsWith("Error") && line.Contains("is damaged") && line.Contains(Copies[0]));
    }

    [Fact]
    public async Task A_change_that_was_through_when_the_service_was_killed_is_through()
    {
        await OlderAsync(BeforeOneStep, "one");
        await StartAsync();
        var copy = Path.Combine(_root, Assert.Single(Copies));
        await SqlInAsync(copy, $"PRAGMA application_id = {(int)DatabaseKind.CopyOfUnfinishedChange}");

        await StartAsync();

        Assert.Equal(DatabaseKind.CopyOfDoneChange, DatabaseStamp.Read(copy)?.Kind);
    }

    [Fact]
    public async Task A_service_that_was_killed_in_the_middle_of_a_change_starts_again()
    {
        await OlderAsync(BeforeOneStep, "one");

        // What Entity Framework leaves behind then, and waits for without an end.
        await SqlAsync("CREATE TABLE IF NOT EXISTS __EFMigrationsLock (Id INTEGER NOT NULL PRIMARY KEY, Timestamp TEXT NOT NULL)", "INSERT INTO __EFMigrationsLock VALUES (1, '2026-12-25')");

        await StartAsync().WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Empty(await PendingAsync());
    }

    [Fact]
    public async Task A_copy_that_is_made_the_database_again_is_one()
    {
        await OlderAsync(BeforeOneStep, "one");
        await StartAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(Database);
        File.Move(Path.Combine(_root, Assert.Single(Copies)), Database);

        await StartAsync();

        // It was changed again, so there is a copy of it again; and it is none itself, whatever name it gets one day.
        Assert.Equal(["one"], await SuitesAsync());
        Assert.Single(Copies);
        Assert.Equal(DatabaseKind.Ordinary, DatabaseStamp.Read(Database)?.Kind);
    }

    [Fact]
    public async Task A_later_version_s_database_names_the_copy_this_one_can_use()
    {
        await OlderAsync(BeforeOneStep, "one");
        await StartAsync();
        await SqlAsync("INSERT INTO __EFMigrationsHistory VALUES ('20990101000000_Later', '12.0')");

        var said = await Assert.ThrowsAsync<DatabaseUnusableException>(() => StartAsync());

        Assert.Equal(ServiceExitCode.DatabaseNewerWithCopy, said.ExitCode);
        Assert.Contains($"'{Path.Combine(_root, Assert.Single(Copies))}'", said.Message);
        Assert.Contains("what was captured since is not in it", said.Message);

        // And not one that is later itself.
        await SqlInAsync(Path.Combine(_root, Copies[0]), "INSERT INTO __EFMigrationsHistory VALUES ('20980101000000_Between', '12.0')");
        said = await Assert.ThrowsAsync<DatabaseUnusableException>(() => StartAsync());
        Assert.Equal(ServiceExitCode.DatabaseNewer, said.ExitCode);
        Assert.DoesNotContain("capframex-copy", said.Message);
        Assert.Single(Copies);
    }

    [Fact]
    public async Task The_window_hears_of_the_copy_and_of_the_change_and_nothing_afterwards()
    {
        await OlderAsync(BeforeOneStep, "one");
        await SqlAsync("CREATE TABLE Big (Data BLOB)", "INSERT INTO Big VALUES (zeroblob(20000000))");
        var told = new List<string>();
        _paths.Asked = () => told.Add(Progress() ?? "nothing");

        await StartAsync();

        Assert.True(told.Count(word => word.StartsWith("copying ")) >= 4, string.Join(", ", told));
        Assert.Contains("copying 100", told);
        Assert.Contains("changing 0", told);
        Assert.Null(Progress());
    }

    [Fact]
    public async Task A_long_step_says_that_it_goes_on_and_can_be_ended_in_the_middle()
    {
        await using var database = new SqliteConnection($"Data Source={Path.Combine(_root, "long")};Pooling=False");
        await database.OpenAsync();
        Run(database, "CREATE TABLE T (N INTEGER)");
        Run(database, "INSERT INTO T VALUES (1)");
        using var end = new CancellationTokenSource();
        var words = 0;

        using (new SqlWatch(database, _ =>
        {
            if (++words == 2)
            {
                end.Cancel();
            }
        }, end.Token))
        {
            // By itself this takes seconds, and then there is no error.
            var said = Assert.Throws<SqliteException>(() => Run(
                database, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 60000000) UPDATE T SET N = (SELECT max(i) FROM n)"));

            Assert.Equal(9, said.SqliteErrorCode);
        }

        // It is as before, and the connection is nobody's any more.
        Assert.Equal(1, Sql.Number(database, "SELECT N FROM T"));
        Assert.Equal(300000, Sql.Number(database, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 300000) SELECT max(i) FROM n"));
    }

    [Theory]
    [InlineData("2.0.0.0")]
    [InlineData("2.1.65.535")]
    [InlineData("199.99.99.999")]
    public async Task The_version_comes_out_as_it_went_in(string version)
    {
        await using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();
        Assert.Null(DatabaseStamp.Read(database).Version);

        DatabaseStamp.Write(database, Version.Parse(version));

        Assert.Equal(version, DatabaseStamp.Read(database).Version?.ToString());

        DatabaseStamp.Write(database, new Version(2, 0, 100, 0));
        Assert.Null(DatabaseStamp.Read(database).Version);
    }

    private async Task StartAsync(long? free = null, CancellationToken cancellationToken = default)
    {
        // As after the end of a process: nothing is open any more.
        SqliteConnection.ClearAllPools();
        await using var provider = new ServiceCollection()
            .AddDbContext<CapFrameXDbContext>(options => options.UseSqlite($"Data Source={Database}").AddInterceptors(UserFileInterceptor.Instance))
            .BuildServiceProvider();
        var service = free is null
            ? new DatabaseMigrationService(provider, _log, _paths, _clock)
            : new DatabaseMigrationService(provider, _log, _paths, _clock) { FreeSpace = _ => free };

        try
        {
            await service.StartAsync(cancellationToken);
            await service.Proving.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            SqliteConnection.ClearAllPools();
        }
    }

    /// <summary>A database of an earlier version with something in it.</summary>
    private async Task OlderAsync(string step, params string[] suites)
    {
        await ToAsync(step);
        await SqlAsync([.. suites.Select(Suite)]);
    }

    private static string Suite(string name) =>
        $"INSERT INTO Suites (Id, Name, Type, CreatedAt, UpdatedAt) VALUES ('{Guid.NewGuid()}', '{name}', 0, '2026-12-25', '2026-12-25')";

    private async Task ToAsync(string step)
    {
        await using (var context = CapFrameXDbContextFactory.Create(Database))
        {
            await context.Database.MigrateAsync(step);
        }

        SqliteConnection.ClearAllPools();
    }

    private async Task<IEnumerable<string>> PendingAsync()
    {
        await using var context = CapFrameXDbContextFactory.Create(Database);

        return await context.Database.GetPendingMigrationsAsync();
    }

    private Task SqlAsync(params string[] statements) => SqlInAsync(Database, statements);

    private static async Task SqlInAsync(string file, params string[] statements)
    {
        await using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        await connection.OpenAsync();
        Run(connection, "BEGIN");

        foreach (var statement in statements)
        {
            Run(connection, statement);
        }

        Run(connection, "COMMIT");
    }

    private static void Run(SqliteConnection connection, string statement) => Sql.Run(connection, statement);

    private async Task<IReadOnlyList<string>> SuitesAsync(string? file = null)
    {
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(_root, file ?? Database)};Pooling=False");
        await connection.OpenAsync();

        return Sql.Texts(connection, "SELECT Name FROM Suites ORDER BY Name");
    }

    /// <summary>Form and rows of a database, without what is only in its head.</summary>
    private static async Task<IReadOnlyList<string>> ContentAsync(string file)
    {
        await using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        await connection.OpenAsync();

        return
        [
            .. Sql.Texts(connection, "SELECT coalesce(sql, name) FROM sqlite_master WHERE name <> '__EFMigrationsLock' ORDER BY name"),
            .. Sql.Texts(connection, "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY 1"),
            .. Sql.Texts(connection, "SELECT Id || Name FROM Suites ORDER BY 1"),
        ];
    }

    private string? Progress()
    {
        var file = Path.Combine(_root, "run", ServiceProgressFile.FileName);

        return File.Exists(file) ? File.ReadAllText(file).TrimEnd() : null;
    }

    private sealed class Paths(string root) : IAppPaths
    {
        /// <summary>Hears that somebody is about to say something, so that what was said before can be read.</summary>
        public Action? Asked { get; set; }

        public string ConfigurationDirectory => root;

        public string DataDirectory => root;

        public string CaptureDirectory => root;

        public string LogDirectory => root;

        public string RuntimeDirectory
        {
            get
            {
                Asked?.Invoke();

                return Path.Combine(root, "run");
            }
        }

        public bool IsPortable => true;
    }

    /// <summary>A day a test chooses, and no waiting.</summary>
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    private sealed class Lines : ILogger<DatabaseMigrationService>
    {
        public List<string> Said { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Said.Add($"{logLevel}: {formatter(state, exception)}");
    }
}
