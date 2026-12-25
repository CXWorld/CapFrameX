using System.IO.Pipes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CapFrameX.Service.Api;
using CapFrameX.Service.Application.Aggregation;
using CapFrameX.Service.Application.Capture;
using CapFrameX.Service.Application.Comparison;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Core.Security;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using CapFrameX.Service.OverlayEditor;
using CapFrameX.Service.Windows.Platform.Files;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Windows.Platform.Tests.Files;

/// <summary>
/// The routes, asked by somebody who has the token and fewer rights than the service: what he cannot do himself they do not do for him
/// (Windows service plan 4, rules 2, 3 and 9). On a real web server with a real database; who is who is said at <see cref="LessUser"/>.
/// </summary>
[Collection(UserRightsCollection.Name)]
public sealed class PrivilegeBoundaryTests : IAsyncLifetime
{
    private readonly LessUser _user = new();
    private WebApplication? _app;
    private HttpClient _client = null!;
    private bool _drafts;

    private string Configuration => Path.Combine(_user.Home, "Configuration");

    private string Captures => Path.Combine(_user.Home, "Captures");

    public Task InitializeAsync() => StartAsync();

    private async Task StartAsync()
    {
        var paths = new WindowsAppPaths(portableRoot: _user.Home);
        var builder = WebApplication.CreateBuilder();

        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton<IPlatformInfo>(new WindowsPlatformInfo());
        builder.Services.AddSingleton<IInstallation>(Installation.Describe(AppContext.BaseDirectory));
        builder.Services.AddSingleton<IAppPaths>(paths);
        builder.Services.AddSingleton<IUserFileAccess>(_user.Access);
        builder.Services.AddSingleton<ILegacyCaptureLocator>(new CapFrameX1CaptureLocator(Path.Combine(_user.Home, "AppSettings.json"), _user.Home));

        // With everything before the shell. What it would recycle is deleted, as the service would do it: these tests run often, and the recycle
        // bin is that of whoever runs them.
        builder.Services.AddSingleton<IFileTrash>(new WindowsFileTrash(file =>
        {
            File.Delete(file);

            return (0, false);
        }));
        builder.Services.AddCapFrameXDatabase(paths);
        builder.Services.AddCapFrameXRecordIndex(paths);
        builder.Services.AddCapFrameXAnalysis();
        builder.Services.AddCapFrameXAggregation();
        builder.Services.AddCapFrameXComparisons();
        builder.Services.AddCapFrameXCapture();
        builder.Services.AddCapFrameXOverlay();
        builder.Services.AddCapFrameXOverlayEditor();
        builder.Services.AddCapFrameXApi(new CapFrameXApiOptions { Token = SessionToken.Generate(), Port = 0 });

        _app = builder.Build();

        // The port is known once it listens. The guard has tests of its own (EveryRouteTests).
        _app.Use((HttpContext context, RequestDelegate next) =>
        {
            context.Request.Headers.Host = "127.0.0.1:0";
            context.Request.Headers[LocalApiGuard.TokenHeaderName] = context.RequestServices.GetRequiredService<SessionToken>().Value;

            return next(context);
        });
        _app.MapCapFrameXApi();
        _app.Services.GetRequiredService<SettingsStore>().Load();
        await _app.StartAsync();

        _client = new HttpClient
        {
            BaseAddress = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()),
        };
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();

        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        _user.Dispose();
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string route, object? body = null) =>
        _client.SendAsync(new HttpRequestMessage(method, "/api/" + route) { Content = body is null ? null : JsonContent.Create(body) });

    private async Task<JsonElement> Get(string route) => await _client.GetFromJsonAsync<JsonElement>("/api/" + route);

    private static string Capture(string folder, string name = "one.json", string comment = "")
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name);
        var times = Enumerable.Range(0, 200).Select(frame => frame * 0.01).ToArray();

        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            Hash = Guid.NewGuid().ToString("N"),
            Info = new { GameName = "Game", ProcessName = "game.exe", Comment = comment, CreationDate = DateTime.UtcNow },
            Runs = new[]
            {
                new { Hash = Guid.NewGuid().ToString("N"), PresentMonRuntime = "DXGI", CaptureData = new { TimeInSeconds = times, MsBetweenPresents = times.Select(_ => 10d) } },
            },
        }));

        return file;
    }

    /// <summary>Has the index read the folder, as its watcher does.</summary>
    private async Task<string[]> IndexAsync()
    {
        using (var scope = _app!.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<RecordIndex>().ScanAsync();
        }

        return [.. (await Get("records")).GetProperty("records").EnumerateArray().Select(record => record.GetProperty("id").GetString()!)];
    }

    /// <summary>Every request that writes or deletes a file; how each one ends does not matter here.</summary>
    private async Task<HttpStatusCode[]> EverythingThatWrites()
    {
        var answers = new List<HttpStatusCode>();

        async Task<JsonElement> Ask(HttpMethod method, string route, object? body = null)
        {
            var response = await Send(method, route, body);
            answers.Add(response.StatusCode);

            return response.IsSuccessStatusCode && response.Content.Headers.ContentLength > 0 ? await response.Content.ReadFromJsonAsync<JsonElement>() : default;
        }

        await Ask(HttpMethod.Patch, "settings", new { appearance = new { theme = "dark" } });
        await Ask(HttpMethod.Post, "capture/ignore", new { name = $"tool{answers.Count}{Guid.NewGuid():N}.exe" });
        await Ask(HttpMethod.Post, "overlay/profiles", new { name = "Victim", copyOf = "Capture-Session" });

        foreach (var profile in (await Get("overlay/profiles")).GetProperty("profiles").EnumerateArray().Select(profile => profile.GetProperty("id").GetString()).ToArray())
        {
            await Ask(HttpMethod.Patch, $"overlay/profiles/{profile}", new { name = $"Renamed {Guid.NewGuid():N}" });
            var session = await Ask(HttpMethod.Post, "overlay/editor", new { profileId = profile });

            if (session.ValueKind == JsonValueKind.Object)
            {
                var id = session.GetProperty("id").GetString();
                var edited = await Ask(HttpMethod.Post, $"overlay/editor/{id}/edit", new
                {
                    revision = session.GetProperty("revision").GetInt32(),
                    operations = new[] { new { op = "addTile", tile = new { kind = "text" }, x = 10, y = 10 } },
                });
                _drafts |= Directory.Exists(Path.Combine(Configuration, "OverlayDrafts")) && Directory.GetFiles(Path.Combine(Configuration, "OverlayDrafts")).Length > 0;
                await Ask(HttpMethod.Post, $"overlay/editor/{id}/save", new { revision = edited.ValueKind == JsonValueKind.Object ? edited.GetProperty("revision").GetInt32() : 1, overwrite = true });
                await Ask(HttpMethod.Delete, $"overlay/editor/{id}");
            }

            await Ask(HttpMethod.Delete, $"overlay/profiles/{profile}");
        }

        foreach (var record in await IndexAsync())
        {
            await Ask(HttpMethod.Patch, $"records/{record}", new { comment = $"changed {Guid.NewGuid():N}" });
            await Ask(HttpMethod.Post, "aggregation", new { recordIds = new[] { record, record } });
            await Ask(HttpMethod.Delete, $"records/{record}");
        }

        await Ask(HttpMethod.Post, "records/import", new { path = Captures });
        await RunAsync(new { });

        // Those hold their captures now: the first is corrected in the database, and each is written once more to be recycled.
        foreach (var record in (await Get("records")).GetProperty("records").EnumerateArray().Select(record => record.GetProperty("id").GetString()).ToArray())
        {
            await Ask(HttpMethod.Patch, $"records/{record}", new { comment = $"changed {Guid.NewGuid():N}" });
            await Ask(HttpMethod.Delete, $"records/{record}");
        }

        await Ask(HttpMethod.Post, "app/shutdown");

        return [.. answers];
    }

    /// <summary>An import in the background, to its end.</summary>
    private async Task<JsonElement> RunAsync(object request)
    {
        (await Send(HttpMethod.Post, "records/import/run", request)).EnsureSuccessStatusCode();
        await _app!.Services.GetRequiredService<RecordImportJob>().Work.WaitAsync(TimeSpan.FromSeconds(60));

        return await Get("records/import/run");
    }

    [Fact]
    public async Task The_user_loses_nothing_by_it()
    {
        var capture = Capture(Captures);
        var answers = await EverythingThatWrites();

        // An aggregate of one record with itself is refused, for what it is.
        Assert.True(_drafts, "no edit was kept, so the drafts were not tried");
        Assert.All(answers, answer => Assert.True((int)answer < 300 || answer is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, string.Join(' ', answers)));
        Assert.True(answers.Count(answer => (int)answer < 300) >= answers.Length - 1, string.Join(' ', answers));
        Assert.False(File.Exists(capture));
        Assert.Contains("dark", File.ReadAllText(Path.Combine(Configuration, SettingsStore.FileName)));
        Assert.True(File.Exists(Path.Combine(_user.Home, "run", ServiceExitFile.FileName)));
        Assert.True(File.Exists(Path.Combine(_user.Home, CapFrameXDatabaseExtensions.FileName)));
        Assert.Empty(LessUser.Contents(_user.Admins));
    }

    [Theory]
    [InlineData("Configuration")]
    [InlineData(@"Configuration\OverlayProfiles")]
    [InlineData(@"Configuration\OverlayDrafts")]
    [InlineData("Captures")]
    [InlineData("run")]
    public async Task A_folder_that_is_a_link_to_an_administrators_changes_nothing_there(string folder)
    {
        // The service has been at work, so it knows names; the same ones lie in the other place.
        Capture(Captures);
        await Send(HttpMethod.Patch, "settings", new { appearance = new { theme = "light" } });
        await Send(HttpMethod.Post, "capture/ignore", new { name = "tool.exe" });
        await Send(HttpMethod.Post, "overlay/profiles", new { name = "Victim", copyOf = "Capture-Session" });
        await Send(HttpMethod.Post, "overlay/profiles", new { name = "Other", copyOf = "Capture-Session" });
        await IndexAsync();

        var path = Path.Combine(_user.Home, folder);
        Directory.CreateDirectory(path);
        CopyTo(path, _user.Admins);
        File.WriteAllText(Path.Combine(_user.Admins, ServiceExitFile.FileName), "of an administrator");
        File.WriteAllText(Path.Combine(_user.Admins, "Victim.json"), "of an administrator");
        var before = LessUser.Contents(_user.Admins);

        Directory.Move(path, path + " aside");
        _user.Link(path, _user.Admins);

        await EverythingThatWrites();

        Assert.Equal(before, LessUser.Contents(_user.Admins));
    }

    private static void CopyTo(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    [Fact]
    public async Task A_database_folder_that_is_a_link_gets_no_database()
    {
        await _app!.DisposeAsync();
        _client.Dispose();
        SqliteConnection.ClearAllPools();
        File.WriteAllText(Path.Combine(_user.Admins, CapFrameXDatabaseExtensions.FileName + "-journal"), "of an administrator");
        var before = LessUser.Contents(_user.Admins);
        var aside = _user.Home + " aside";

        Directory.Move(_user.Home, aside);
        _user.Link(_user.Home, _user.Admins);

        await Assert.ThrowsAnyAsync<Exception>(StartAsync);

        Assert.Equal(before, LessUser.Contents(_user.Admins));
        SqliteConnection.ClearAllPools();
        Directory.Delete(_user.Home, recursive: false);
        Directory.Move(aside, _user.Home);
    }

    [Theory]
    [InlineData(".tmp")]
    [InlineData(".tmp-journal")]
    [InlineData("")]
    public async Task A_link_in_the_place_of_the_copy_of_the_database_leads_nowhere(string end)
    {
        await _app!.DisposeAsync();
        _client.Dispose();
        var database = Path.Combine(_user.Home, CapFrameXDatabaseExtensions.FileName);

        await using (var context = CapFrameXDbContextFactory.Create(database))
        {
            context.Suites.Add(new Suite { Id = Guid.NewGuid(), Name = "of the user" });
            await context.SaveChangesAsync();
            await context.Database.MigrateAsync(context.Database.GetMigrations().SkipLast(1).Last());
        }

        SqliteConnection.ClearAllPools();
        var version = typeof(CapFrameXDbContext).Assembly.GetName().Version;
        var name = $"capframex-copy-{version}-{DateTime.Now:yyyy-MM-dd}.db";
        File.WriteAllText(Path.Combine(_user.Admins, "victim"), "of an administrator");
        var before = LessUser.Contents(_user.Admins);
        _user.Link(Path.Combine(_user.Home, name + end), _user.Admins);

        if (end.Length == 0)
        {
            // Another name is as good.
            await StartAsync();
            Assert.True(File.Exists(Path.Combine(_user.Home, name.Replace(".db", "-2.db"))));
        }
        else
        {
            Assert.Equal(ServiceExitCode.DatabaseNotCopied, (await Assert.ThrowsAsync<DatabaseUnusableException>(StartAsync)).ExitCode);
        }

        Assert.Equal(before, LessUser.Contents(_user.Admins));
        SqliteConnection.ClearAllPools();
        Directory.Delete(Path.Combine(_user.Home, name + end), recursive: false);
    }

    [Fact]
    public async Task What_the_database_says_is_no_reason_to_touch_a_file()
    {
        Capture(Captures);
        var id = Assert.Single(await IndexAsync());
        var victim = Capture(_user.Admins, "victim.json", "of an administrator");
        var before = LessUser.Contents(_user.Admins);

        // The database is the user's file. Any program of his can write into it which capture the record is.
        _user.Link(Path.Combine(Captures, "more"), _user.Admins);

        foreach (var name in new[] { victim, Path.Combine(Captures, "more", "victim.json"), Path.Combine(Captures, "..", "..", "Admins", "victim.json") })
        {
            await SayInTheDatabase(name);
            Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Patch, $"records/{id}", new { comment = "changed" })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Delete, $"records/{id}")).StatusCode);
            Assert.Equal(before, LessUser.Contents(_user.Admins));
        }
    }

    [Fact]
    public async Task A_file_beside_the_captures_is_none()
    {
        // The user could delete these himself. By these routes only captures go, and they lie in one folder.
        Capture(Captures);
        var id = Assert.Single(await IndexAsync());

        foreach (var name in new[] { Capture(Path.Combine(_user.Home, "Documents")), Capture(Captures + " of last year"), Path.Combine(Captures, "..", "Documents", "one.json") })
        {
            await SayInTheDatabase(name);

            foreach (var response in new[] { await Send(HttpMethod.Patch, $"records/{id}", new { comment = "changed" }), await Send(HttpMethod.Delete, $"records/{id}") })
            {
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Contains("is not in the capture folder", await response.Content.ReadAsStringAsync());
            }

            Assert.DoesNotContain("changed", File.ReadAllText(name));
        }
    }

    [Fact]
    public async Task Where_a_capture_came_from_is_no_reason_to_touch_a_file_either()
    {
        // The record holds its capture, and the database says which file in the capture folder it was. When the record is deleted, that
        // file goes to the recycle bin.
        var victim = Capture(_user.Admins, "victim.json", "of an administrator");
        var beside = Capture(Path.Combine(_user.Home, "Documents"));
        _user.Link(Path.Combine(_user.Home, "Captures more"), _user.Admins);
        var before = LessUser.Contents(_user.Admins);

        foreach (var name in new[]
        {
            victim,
            beside,
            Path.Combine(Captures, "..", "..", "Admins", "victim.json"),
            Path.Combine(Captures, "..", "Captures more", "victim.json"),
            Path.Combine(Captures, "..", "Documents", "one.json"),
            @"..\..\Admins\victim.json",
        })
        {
            Capture(Captures);
            Assert.Equal(1, (await RunAsync(new { path = Captures })).GetProperty("imported").GetInt32());
            var id = Assert.Single((await Get("records")).GetProperty("records").EnumerateArray()).GetProperty("id").GetString();
            var file = new FileInfo(Path.IsPathRooted(name) ? name : victim);
            await WriteIntoTheDatabase("UPDATE Sessions SET ImportedFrom = $path", name);
            await WriteIntoTheDatabase(
                $"UPDATE CaptureFiles SET Path = $path, Size = {file.Length}, ModifiedUtc = '{file.LastWriteTimeUtc:yyyy-MM-dd HH:mm:ss.FFFFFFF}'", name);

            Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"records/{id}")).StatusCode);

            Assert.Equal(before, LessUser.Contents(_user.Admins));
            Assert.True(File.Exists(beside));
        }
    }

    private Task SayInTheDatabase(string capture) => WriteIntoTheDatabase("UPDATE Sessions SET SourceFilePath = $path", capture);

    private async Task WriteIntoTheDatabase(string statement, string path)
    {
        await using var database = new SqliteConnection($"Data Source={Path.Combine(_user.Home, CapFrameXDatabaseExtensions.FileName)}");
        await database.OpenAsync();
        await using var command = database.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("$path", path);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Only_a_capture_the_index_knows_is_deleted()
    {
        var capture = Capture(Captures);
        var id = Assert.Single(await IndexAsync());
        var unknown = Capture(Captures, "unknown.json");

        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Delete, $"records/{Guid.NewGuid()}")).StatusCode);

        // A name is no id, whatever it is made of.
        foreach (var name in new[] { "unknown.json", "..%2FCaptures%2Funknown.json", "..%5CCaptures%5Cunknown.json", Uri.EscapeDataString(unknown), "%2e%2e" })
        {
            Assert.True((await Send(HttpMethod.Delete, $"records/{name}")).StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
        }

        Assert.True(File.Exists(capture) && File.Exists(unknown));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"records/{id}")).StatusCode);
        Assert.False(File.Exists(capture));
        Assert.True(File.Exists(unknown));
    }

    [Theory]
    [InlineData(@"{admins}\Captures")]
    [InlineData(@"{others}\Captures")]
    [InlineData(@"{home}\..\Admins\Captures")]
    [InlineData(@"{home}\link\Captures")]
    [InlineData(@"{home}\link")]
    [InlineData(@"{windows}\Temp\{new}")]
    [InlineData(@"{programs}\{new}")]
    [InlineData(@"{users}\{new}\Captures")]
    [InlineData(@"\\?\{admins}\Captures")]
    [InlineData(@"\\.\{admins}\Captures")]
    [InlineData(@"\\localhost\pipe\x")]
    [InlineData(@"{home}\Captures:stream")]
    [InlineData(@"{home}\nul")]
    [InlineData(@"{home}\com1.json")]
    [InlineData(@"{home}\one \two")]
    [InlineData("Captures")]
    [InlineData(@"\Captures")]
    [InlineData("C:Captures")]
    public async Task The_captures_go_into_no_folder_that_is_not_the_users(string wanted)
    {
        _user.Link(Path.Combine(_user.Home, "link"), _user.Admins);
        var folder = wanted.Replace("{admins}", _user.Admins).Replace("{others}", _user.Others).Replace("{home}", _user.Home)
            .Replace("{windows}", Environment.GetFolderPath(Environment.SpecialFolder.Windows))
            .Replace("{programs}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
            .Replace("{users}", Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))
            .Replace("{new}", $"CapFrameX test {Guid.NewGuid():N}");
        var before = (await Get("settings")).GetProperty("paths").GetProperty("captureDirectory").GetString();
        var there = Directory.GetFileSystemEntries(_user.Home).Order().ToArray();

        var response = await Send(HttpMethod.Patch, "settings", new { paths = new { captureDirectory = folder } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(before, (await Get("settings")).GetProperty("paths").GetProperty("captureDirectory").GetString());
        Assert.Empty(Directory.GetFileSystemEntries(_user.Admins));
        Assert.Empty(Directory.GetFileSystemEntries(_user.Others));
        Assert.Equal(there, Directory.GetFileSystemEntries(_user.Home).Order());
        Assert.False(wanted.Contains("{new}", StringComparison.Ordinal) && Directory.Exists(folder), folder);
    }

    [Fact]
    public async Task The_captures_may_go_into_a_folder_of_the_users_behind_a_link_of_his()
    {
        var elsewhere = _user.Folder("Another drive");
        var link = _user.Link(Path.Combine(_user.Home, "My captures"), elsewhere);

        var response = await Send(HttpMethod.Patch, "settings", new { paths = new { captureDirectory = Path.Combine(link, "2026") } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // What is called so stays called so, and works: found, changed, deleted.
        Assert.Equal(Path.Combine(link, "2026"), (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paths").GetProperty("captureDirectory").GetString());
        var capture = Capture(Path.Combine(elsewhere, "2026"));
        var id = Assert.Single(await IndexAsync());
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Patch, $"records/{id}", new { comment = "changed" })).StatusCode);
        Assert.Contains("changed", File.ReadAllText(capture));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"records/{id}")).StatusCode);
        Assert.False(File.Exists(capture));
    }

    [Fact]
    public async Task An_import_reads_nothing_the_user_could_not_read()
    {
        const string secret = "Zecret";
        var hidden = Path.Combine(_user.Home, "hidden.json");
        File.WriteAllText(hidden, secret);
        LessUser.HideFromUser(hidden);
        Assert.Equal(secret, File.ReadAllText(hidden));

        var link = _user.Link(Path.Combine(_user.Home, "link"), _user.Folder("behind"));
        var behind = Path.Combine(link, "hidden.json");
        File.WriteAllText(behind, secret);
        LessUser.HideFromUser(behind);

        foreach (var path in new[] { hidden, behind, link })
        {
            var response = await Send(HttpMethod.Post, "records/import", new { path });
            var answer = await response.Content.ReadAsStringAsync();

            // The reader's error would name the letter it stumbled on.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("could not be read", answer);
            Assert.DoesNotContain("not a capture file", answer);
            Assert.DoesNotContain("parsing", answer);

            // In the background it is the same, and the sentence for the user has nothing of the contents either.
            var run = await RunAsync(new { path });
            Assert.Equal((1, 0), (run.GetProperty("failed").GetInt32(), run.GetProperty("imported").GetInt32()));
            Assert.Equal("The file may not be read.", run.GetProperty("failures")[0].GetProperty("reason").GetString());
        }
    }

    [Fact]
    public async Task An_export_gives_out_nothing_the_user_could_not_read()
    {
        const string secret = "Zecret";
        Capture(Captures);
        var id = Assert.Single(await IndexAsync());
        var hidden = Path.Combine(Captures, "hidden.json");
        File.WriteAllText(hidden, secret);
        LessUser.HideFromUser(hidden);

        // Which file the capture is says the database, and that is the user's own file.
        await SayInTheDatabase(hidden);

        var one = await Send(HttpMethod.Get, $"records/{id}/file");
        Assert.Equal(HttpStatusCode.Conflict, one.StatusCode);
        Assert.DoesNotContain(secret, await one.Content.ReadAsStringAsync());

        var all = await Send(HttpMethod.Post, "records/export", new { });
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        using var archive = new System.IO.Compression.ZipArchive(await all.Content.ReadAsStreamAsync());
        Assert.Equal(["Not exported.txt"], archive.Entries.Select(entry => entry.FullName));
        using var list = new StreamReader(archive.Entries[0].Open());
        Assert.DoesNotContain(secret, await list.ReadToEndAsync());
        Assert.Equal("CapFrameX export: 0 of 1", archive.Comment);
    }

    [Fact]
    public async Task A_folder_that_is_closed_to_the_user_is_not_taken_for_an_empty_one()
    {
        // Its records would be gone from the index, and from every comparison they are in.
        Capture(Captures);
        var closed = Path.GetDirectoryName(Capture(Path.Combine(Captures, "closed"), "two.json"))!;
        Assert.Equal(2, (await IndexAsync()).Length);
        LessUser.HideFromUser(closed);

        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(IndexAsync);
        Assert.Equal(2, (await Get("records")).GetProperty("records").GetArrayLength());

        // An import takes what it gets.
        var import = await Send(HttpMethod.Post, "records/import", new { path = Captures });
        Assert.Equal(1, (await import.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData(@"\\.\pipe\{pipe}")]
    [InlineData(@"\\?\pipe\{pipe}")]
    [InlineData(@"\\localhost\pipe\{pipe}")]
    [InlineData(@"//localhost/pipe/{pipe}")]
    [InlineData(@"\\127.0.0.1\PIPE\{pipe}")]
    public async Task An_import_opens_no_pipe(string path)
    {
        var name = "cfx-boundary-" + Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var somebody = pipe.WaitForConnectionAsync();

        foreach (var route in new[] { "records/import", "records/import/run" })
        {
            var response = await Send(HttpMethod.Post, route, new { path = path.Replace("{pipe}", name) });

            // Refused by its name: to ask whether there is such a file would open it already.
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Matches("names (a device|no folder or file of another PC)", await response.Content.ReadAsStringAsync());
            Assert.False(somebody.IsCompleted);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("one.json")]
    [InlineData(@"..\one.json")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"{home}\Captures\one.json:stream")]
    [InlineData(@"{home}\con")]
    public async Task An_import_takes_only_a_path(string path)
    {
        Capture(Captures);

        foreach (var route in new[] { "records/import", "records/import/run" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, route, new { path = path.Replace("{home}", _user.Home) })).StatusCode);
        }

        Assert.Empty((await Get("records")).GetProperty("records").EnumerateArray());
    }

    [Theory]
    [InlineData("..%2FServiceSettings")]
    [InlineData("..%5CServiceSettings")]
    [InlineData("%2e%2e%5CServiceSettings")]
    [InlineData("Victim.json")]
    [InlineData("Victim%3Astream")]
    [InlineData("Victim.")]
    [InlineData("victim")]
    [InlineData("nul")]
    public async Task A_design_is_asked_for_by_its_id_and_not_by_a_path(string id)
    {
        await Send(HttpMethod.Patch, "settings", new { appearance = new { theme = "light" } });
        await Send(HttpMethod.Post, "overlay/profiles", new { name = "Victim", copyOf = "Capture-Session" });
        var before = LessUser.Contents(Configuration);
        var name = Uri.UnescapeDataString(id);

        foreach (var response in new[]
        {
            await Send(HttpMethod.Get, $"overlay/profiles/{id}"),
            await Send(HttpMethod.Patch, $"overlay/profiles/{id}", new { name = "Other" }),
            await Send(HttpMethod.Delete, $"overlay/profiles/{id}"),
            await Send(HttpMethod.Get, $"overlay/editor/contents/{id}"),
            await Send(HttpMethod.Post, "overlay/profiles", new { name = "Copy", copyOf = name }),
            await Send(HttpMethod.Post, "overlay/profiles", new { name = "New", template = name }),
            await Send(HttpMethod.Post, "overlay/editor", new { profileId = name }),
            await Send(HttpMethod.Post, "overlay/preview", new { profileId = name }),
            await Send(HttpMethod.Post, "overlay/active", new { profileId = name }),
        })
        {
            Assert.InRange((int)response.StatusCode, 400, 499);
        }

        Assert.Equal(before, LessUser.Contents(Configuration));
    }

    [Theory]
    [InlineData(@"..\..\evil")]
    [InlineData("../evil")]
    [InlineData("nul")]
    [InlineData("a:b")]
    [InlineData("con.")]
    public async Task The_name_of_a_design_makes_a_file_in_its_folder_or_none(string name)
    {
        await Send(HttpMethod.Post, "overlay/profiles", new { name, copyOf = "Capture-Session" });

        Assert.All(
            Directory.GetFiles(_user.Home, "*", SearchOption.AllDirectories).Where(file => Path.GetFileName(file) is var made && !made.StartsWith("capframex.db", StringComparison.Ordinal)),
            file => Assert.Matches(@"\\Configuration\\OverlayProfiles\\[A-Za-z0-9-]+\.json$", file));
    }
}
