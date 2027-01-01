using System.Net;
using CapFrameX.Service.Application.Updates;
using CapFrameX.Service.Contracts.Settings;
using CapFrameX.Service.Contracts.Updates;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.Shared.Tests.Updates;

/// <summary>What CapFrameX offers, fetches and runs of what an update server says. The server may say anything.</summary>
public sealed class AppUpdatesTests
{
    [Fact]
    public async Task The_newest_release_is_offered_with_what_is_said_about_it()
    {
        using var server = new UpdateServer();
        server.Release("2.0.1.0");
        server.Release("2.0.2.0");
        server.Release("2.1.0.3");
        server.Release("2.2.0.0", "beta");

        var now = await server.Updates.CheckAsync();

        Assert.Equal((UpdateStates.Available, "2.0.1.0"), (now.State, now.Installed));
        Assert.Equal(server.Time.GetUtcNow(), now.CheckedAt);
        Assert.Equal(["2.2.0.0", "2.1.0.3", "2.0.2.0"], now.Releases!.Select(release => release.Version));
        Assert.Equivalent(
            new UpdateReleaseDto(
                "2.1.0.3", false, new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero), "About 2.1.0.3.", ["One", "Two"],
                UpdateServer.Setup.Length, false),
            now.Release, strict: true);
        Assert.Equal([UpdateStates.Checking, UpdateStates.Available], server.Told.Select(told => told.State));
        Assert.Equal([AppUpdates.Address], server.Asked);
    }

    [Fact]
    public async Task There_is_nothing_newer_than_the_newest()
    {
        using var server = new UpdateServer("2.1.0.0");
        server.Release("2.1.0.0");
        server.Release("2.0.0.0");
        server.Release("1.9.4.0");

        var now = await server.Updates.CheckAsync();

        Assert.Equal(UpdateStates.Current, now.State);
        Assert.Null(now.Release);

        // An older one can be chosen. 1.x cannot: it does not read the database.
        Assert.Equal(("2.0.0.0", true), Assert.Single(now.Releases!.Select(release => (release.Version, release.Older))));
    }

    [Fact]
    public async Task A_beta_is_for_those_who_want_one_or_have_one()
    {
        using var server = new UpdateServer();
        server.Release("2.0.1.0");
        server.Release("2.1.0.0", "beta");
        Assert.Equal(UpdateStates.Current, (await server.Updates.CheckAsync()).State);

        await server.SetAsync(new UpdateSettingsPatch(Betas: true));
        Assert.Equal("2.1.0.0", (await server.Updates.CheckAsync()).Release!.Version);

        using var ofBeta = new UpdateServer("2.0.9.0");
        ofBeta.Release("2.0.9.0", "beta");
        ofBeta.Release("2.1.0.0", "beta");
        Assert.Equal("2.1.0.0", (await ofBeta.Updates.CheckAsync()).Release!.Version);
    }

    [Fact]
    public async Task What_cannot_be_used_is_left_out_and_the_rest_counts()
    {
        using var server = new UpdateServer();
        server.Release("2.9.0", "release");
        server.Release("1.9.3.3", otherwise: release => release["package"]!["url"] = "/CapFrameX-1.9.3.3.msi");
        server.Release("2.9.0.1", "nightly");
        server.Release("2.9.0.2", otherwise: release => release.Remove("package"));
        server.Release("2.9.0.3", otherwise: release => release["package"]!["url"] = "https://elsewhere.example/CapFrameXSetup.exe");
        server.Release("2.9.0.4", otherwise: release => release["package"]!["url"] = "http://updates.capframex.com/CapFrameXSetup.exe");
        server.Release("2.9.0.11", otherwise: release => release["package"]!["url"] = "http://updates.capframex.com:443/CapFrameXSetup.exe");
        server.Release("2.9.0.5", otherwise: release => release["package"]!["url"] = "https://updates.capframex.com:444/CapFrameXSetup.exe");
        server.Release("2.9.0.6", otherwise: release => release["package"]!["url"] = "/CapFrameX.msi");
        server.Release("2.9.0.7", otherwise: release => release["package"]!["sha256"] = "abc");
        server.Release("2.9.0.8", otherwise: release => release["package"]!["size"] = 0);
        server.Release("2.9.0.9", otherwise: release => release["package"]!["size"] = 3L << 30);
        server.Release("2.9.0.10", otherwise: release => release["version"] = 7);
        server.Release("2.1.0.0", otherwise: release =>
        {
            release["releaseDate"] = "some day";
            release["summary"] = new string('x', 5000);
            release.Remove("highlights");
        });

        // The same version twice is one.
        server.Release("2.1.0.0", "beta");

        var now = await server.Updates.CheckAsync();

        var one = Assert.Single(now.Releases!);
        Assert.Equal(("2.1.0.0", false), (one.Version, one.Beta));
        Assert.Null(one.ReleasedAt);
        Assert.Equal(4000, one.Summary!.Length);
        Assert.Empty(one.Highlights);
    }

    [Fact]
    public void What_was_left_out_is_named_once_and_1_x_is_none_of_it()
    {
        var address = new Uri("https://updates.example/api/v2/releases");
        var said = new List<string>();

        // As the list was on 2026-12-25: packages of 1.x, which are no setups.
        var releases = UpdateCatalog.Read(
            """
            {"schemaVersion":2,"releases":[
              {"version":"1.9.3.3","channel":"release","package":{"url":"/a.msi","sha256":"x","size":1}},
              {"version":"2.0.0.0","channel":"release","package":{"url":"/a.msi","sha256":"x","size":1}},
              {"channel":"release"}, 7]}
            """u8.ToArray(),
            address,
            said.Add);

        Assert.Empty(releases);
        Assert.Equal(["2.0.0.0: its package is no setup.", "An entry without a version of four numbers.", "An entry without a version of four numbers."], said);
    }

    public static TheoryData<string> Useless => ["", "no JSON", "[]", "{}", """{"schemaVersion":3,"releases":[]}""", """{"schemaVersion":2}""", new string(' ', (2 << 20) + 1)];

    [Theory]
    [MemberData(nameof(Useless))]
    public async Task A_list_of_another_kind_is_an_error_and_says_so(string list)
    {
        using var server = new UpdateServer { List = () => UpdateServer.Json(list) };

        var now = await server.Updates.CheckAsync();

        Assert.Equal((UpdateStates.Failed, "The update server sent a list this version cannot read."), (now.State, now.Detail));

        // It was there all the same.
        Assert.True(now.ServerReachable);
    }

    [Theory]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Nobody_is_followed_anywhere_else(HttpStatusCode code)
    {
        using var server = new UpdateServer
        {
            List = () => new HttpResponseMessage(code) { Headers = { Location = new Uri("https://elsewhere.example/") } },
        };

        var now = await server.Updates.CheckAsync();

        Assert.Equal((UpdateStates.Failed, "The update server could not be reached."), (now.State, now.Detail));
        Assert.Single(server.Asked);
    }

    [Fact]
    public async Task Whether_the_server_answers_is_told_from_the_first_look_on()
    {
        using var server = new UpdateServer();
        server.Release("2.1.0.0");
        Assert.Null(server.Updates.Current.ServerReachable);

        Assert.True((await server.Updates.CheckAsync()).ServerReachable);

        // Nobody claims anything before the first answer, and nothing else was asked for to learn it.
        Assert.Equal([(UpdateStates.Checking, null), (UpdateStates.Available, true)], server.Told.Select(told => (told.State, told.ServerReachable)));
        Assert.Equal([AppUpdates.Address], server.Asked);
    }

    [Fact]
    public async Task A_server_that_says_nothing_is_not_reachable_once_patience_ends()
    {
        using var server = new UpdateServer { Silent = true };
        var look = server.Updates.CheckAsync();

        server.Time.Advance(TimeSpan.FromSeconds(14));
        await Task.Delay(100);
        Assert.False(look.IsCompleted);
        Assert.Null(server.Updates.Current.ServerReachable);

        server.Time.Advance(TimeSpan.FromSeconds(1));
        var now = await look.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((UpdateStates.Failed, "The update server could not be reached.", false), (now.State, now.Detail, now.ServerReachable));
    }

    public static TheoryData<string, Func<HttpResponseMessage>> NoAnswers => new()
    {
        { "a refused connection", () => throw new HttpRequestException(HttpRequestError.ConnectionError, "No connection could be made.") },
        { "a name nobody knows", () => throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known.") },
        { "a list that breaks off", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Broken()) } },
        { "an error instead of a list", () => new HttpResponseMessage(HttpStatusCode.BadGateway) },
    };

    [Theory]
    [MemberData(nameof(NoAnswers))]
    public async Task A_server_without_a_list_is_not_reachable(string what, Func<HttpResponseMessage> list)
    {
        using var server = new UpdateServer { List = list };

        var now = await server.Updates.CheckAsync();

        Assert.True(now.ServerReachable is false, what);
        Assert.Equal((UpdateStates.Failed, "The update server could not be reached."), (now.State, now.Detail));
    }

    [Fact]
    public async Task What_the_last_look_found_counts_until_the_next_one_has_ended()
    {
        using var server = new UpdateServer { List = () => throw new HttpRequestException("No connection could be made.") };
        server.Release("2.1.0.0");
        Assert.False((await server.Updates.CheckAsync()).ServerReachable);

        // Asked again, it is still the one that did not answer, also when somebody loses patience before it does.
        server.Silent = true;
        using (var end = new CancellationTokenSource())
        {
            var look = server.Updates.CheckAsync(end.Token);
            Assert.Equal((UpdateStates.Checking, false), State(server.Updates.Current));
            await end.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => look);
            Assert.Equal((UpdateStates.Unknown, false), State(server.Updates.Current));
        }

        (server.Silent, server.List) = (false, null);
        Assert.Equal((UpdateStates.Available, true), State(await server.Updates.CheckAsync()));

        // The other way round as well, and with a package that is here already.
        await server.Updates.Download("2.1.0.0").Done;
        server.List = () => throw new HttpRequestException("No connection could be made.");
        Assert.Equal((UpdateStates.Ready, false), State(await server.Updates.CheckAsync()));
        Assert.Equal((UpdateStates.Checking, true), State(server.Told[^2]));

        static (string, bool?) State(UpdatesDto now) => (now.State, now.ServerReachable);
    }

    [Fact]
    public async Task It_is_fetched_on_request_and_says_how_far_it_is()
    {
        using var server = new UpdateServer();
        server.Release("2.1.0.0");
        await server.Updates.CheckAsync();

        var (now, done) = server.Updates.Download("2.1.0.0");
        Assert.Equal((UpdateStates.Downloading, 0), (now.State, now.Percent));
        await done;

        Assert.Equal(UpdateStates.Ready, server.Updates.Current.State);
        Assert.Equal(new Version(2, 1, 0, 0), server.Here);
        Assert.Equal(new Uri("https://updates.capframex.com/packages/2.1.0.0/CapFrameXSetup.exe"), server.Asked[^1]);
        var percent = server.Told.Where(told => told.State == UpdateStates.Downloading).Select(told => told.Percent!.Value).ToArray();
        Assert.Equal(100, percent[^1]);
        Assert.Equal(percent.Order(), percent);

        // Looked for again it is still here, and not fetched twice.
        Assert.Equal(UpdateStates.Ready, (await server.Updates.CheckAsync()).State);
    }

    [Fact]
    public async Task Only_what_was_announced_is_taken()
    {
        var wrong = (byte[])UpdateServer.Setup.Clone();
        wrong[1000] ^= 1;

        foreach (var (sent, problem) in new[]
        {
            (Of(wrong), "What was downloaded is not what the update server announced."),
            (Of([.. UpdateServer.Setup, 1]), "What the update server sends is not what it announced."),
            (Of([.. UpdateServer.Setup, 1], says: null), "What the update server sends is not what it announced."),
            (Of(UpdateServer.Setup[..^1], says: null), "The download broke off."),
            (() => new HttpResponseMessage(HttpStatusCode.Found), "The update could not be downloaded."),
            (() => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(UpdateServer.Setup), RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://elsewhere.example/x.exe"),
            }, "What the update server sends is not what it announced."),
        })
        {
            using var server = new UpdateServer { Package = sent };
            server.Release("2.1.0.0");
            await server.Updates.CheckAsync();

            await server.Updates.Download("2.1.0.0").Done;

            var now = server.Updates.Current;
            Assert.Equal((UpdateStates.Failed, problem), (now.State, now.Detail));
            Assert.Null(server.Here);
            Assert.Throws<UpdateRefusedException>(() => server.Updates.Install("2.1.0.0"));
        }

        static Func<HttpResponseMessage> Of(byte[] content, bool? says = true) => () =>
        {
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = says is null ? new StreamContent(new Unmeasured(content)) : new ByteArrayContent(content) };

            return answer;
        };
    }

    [Fact]
    public async Task One_that_is_not_genuine_goes_at_once_and_the_reason_is_told()
    {
        using var server = new UpdateServer { NotGenuine = "The update is not signed by the publisher of CapFrameX." };
        server.Release("2.1.0.0");
        await server.Updates.CheckAsync();

        await server.Updates.Download("2.1.0.0").Done;

        Assert.Equal((UpdateStates.Failed, server.NotGenuine), (server.Updates.Current.State, server.Updates.Current.Detail));
        Assert.Null(server.Here);
    }

    [Fact]
    public async Task A_download_that_does_not_get_done_has_failed_and_was_not_stopped()
    {
        using var server = new UpdateServer();
        server.Release("2.1.0.0");
        await server.Updates.CheckAsync();
        server.Silent = true;
        var (_, done) = server.Updates.Download("2.1.0.0");

        server.Time.Advance(TimeSpan.FromMinutes(59));
        await Task.Delay(100);
        Assert.Equal(UpdateStates.Downloading, server.Updates.Current.State);

        server.Time.Advance(TimeSpan.FromMinutes(1));
        await done.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((UpdateStates.Failed, "The update could not be downloaded."), (server.Updates.Current.State, server.Updates.Current.Detail));
        Assert.Null(server.Here);

        // It can be tried again at once.
        server.Silent = false;
        await server.Updates.Download("2.1.0.0").Done;
        Assert.Equal(UpdateStates.Ready, server.Updates.Current.State);
    }

    [Fact]
    public async Task A_download_can_be_stopped_and_leaves_nothing()
    {
        using var gate = new Gate(UpdateServer.Setup);
        using var server = new UpdateServer { Package = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(gate) } };
        server.Release("2.1.0.0");
        server.Release("2.0.2.0");
        await server.Updates.CheckAsync();
        var (_, done) = server.Updates.Download("2.1.0.0");

        // One thing at a time.
        Assert.Throws<UpdateRefusedException>(() => server.Updates.Download("2.0.2.0"));
        Assert.Equal(UpdateStates.Downloading, (await server.Updates.CheckAsync()).State);

        server.Updates.Cancel();
        await done.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((UpdateStates.Available, "2.1.0.0"), (server.Updates.Current.State, server.Updates.Current.Release!.Version));
        Assert.Null(server.Here);

        server.Package = null;
        await server.Updates.Download("2.1.0.0").Done;
        Assert.Equal(UpdateStates.Ready, server.Updates.Current.State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2.1")]
    [InlineData("1.9.4.0")]
    [InlineData("2.0.1.0")]
    [InlineData("https://elsewhere.example/x.exe")]
    public async Task Only_a_version_of_the_list_can_be_fetched(string? version)
    {
        using var server = new UpdateServer();
        server.Release("2.1.0.0");
        server.Release("2.0.1.0");
        server.Release("1.9.4.0");
        await server.Updates.CheckAsync();

        Assert.Throws<UpdateRefusedException>(() => server.Updates.Download(version));
        Assert.Single(server.Asked);
    }

    [Fact]
    public async Task The_setup_runs_when_the_user_says_so()
    {
        var capture = (string?)"A capture is running.";
        using var server = new UpdateServer(busy: () => capture);
        server.Release("2.1.0.0");
        server.Release("2.0.0.0");
        Assert.Throws<UpdateRefusedException>(() => server.Updates.Install("2.1.0.0"));
        await server.Updates.CheckAsync();
        await server.Updates.Download("2.1.0.0").Done;
        Assert.Empty(server.Run);

        // Not another than he sees, and not into a capture.
        Assert.Equal("That version has not been downloaded.", Assert.Throws<UpdateRefusedException>(() => server.Updates.Install("2.0.0.0")).Message);
        Assert.Equal(capture, Assert.Throws<UpdateRefusedException>(() => server.Updates.Install("2.1.0.0")).Message);

        capture = null;
        Assert.Equal(UpdateStates.Installing, server.Updates.Install("2.1.0.0").State);
        Assert.Equal([(new Version(2, 1, 0, 0), false)], server.Run);

        // Nothing comes in between.
        Assert.Throws<UpdateRefusedException>(() => server.Updates.Install("2.1.0.0"));
        Assert.Throws<UpdateRefusedException>(() => server.Updates.Download("2.0.0.0"));
        Assert.Equal(UpdateStates.Installing, (await server.Updates.CheckAsync()).State);

        // Whoever is still here has not been replaced.
        server.Ended.SetResult("The setup was cancelled.");
        await Until(() => server.Updates.Current.State == UpdateStates.Ready);
        Assert.Equal("The setup was cancelled.", server.Updates.Current.Detail);
    }

    [Fact]
    public async Task A_setup_that_does_not_start_is_no_installation()
    {
        using var server = new UpdateServer { NotStarted = "Somebody else can change it." };
        server.Release("2.1.0.0");
        await server.Updates.CheckAsync();
        await server.Updates.Download("2.1.0.0").Done;

        Assert.Equal(server.NotStarted, Assert.Throws<UpdateRefusedException>(() => server.Updates.Install("2.1.0.0")).Message);
        Assert.Equal((UpdateStates.Ready, server.NotStarted), (server.Updates.Current.State, server.Updates.Current.Detail));
    }

    [Fact]
    public async Task An_older_version_is_told_to_be_one_and_stays_chosen()
    {
        using var server = new UpdateServer();
        server.Release("2.1.0.0");
        server.Release("2.0.0.0");
        await server.Updates.CheckAsync();
        await server.Updates.Download("2.0.0.0").Done;

        // The next look does not take it away for the newer one, and neither does a server that is not there.
        Assert.Equal((UpdateStates.Ready, "2.0.0.0"), State(await server.Updates.CheckAsync()));
        server.List = () => new HttpResponseMessage(HttpStatusCode.BadGateway);
        Assert.Equal((UpdateStates.Ready, "2.0.0.0"), State(await server.Updates.CheckAsync()));

        server.Updates.Install("2.0.0.0");
        Assert.Equal([(new Version(2, 0, 0, 0), true)], server.Run);

        static (string, string?) State(UpdatesDto now) => (now.State, now.Release?.Version);
    }

    [Fact]
    public async Task Where_somebody_else_updates_it_nobody_is_asked_anything()
    {
        using var server = new UpdateServer { Availability = PlatformAvailability.Unavailable("The package manager does.") };
        server.Release("2.1.0.0");

        Assert.Equal((UpdateStates.Unavailable, "The package manager does."), (server.Updates.Current.State, server.Updates.Current.Detail));
        Assert.Null(server.Updates.Current.ServerReachable);
        await Assert.ThrowsAsync<UpdateRefusedException>(() => server.Updates.CheckAsync());
        Assert.Throws<UpdateRefusedException>(() => server.Updates.Download("2.1.0.0"));
        Assert.Throws<UpdateRefusedException>(() => server.Updates.Install("2.1.0.0"));

        using var watch = Watch(server);
        await watch.StartAsync(CancellationToken.None);
        server.Time.Advance(TimeSpan.FromDays(3));
        Assert.Empty(server.Asked);
    }

    [Fact]
    public async Task It_looks_by_itself_soon_after_the_start_and_once_a_day()
    {
        using var server = new UpdateServer("2.1.0.0");
        server.Release("2.1.0.0");
        server.Release("2.0.0.0");
        server.Create(new Version(2, 1, 0, 0)).Dispose();
        using var watch = Watch(server);
        await watch.StartAsync(CancellationToken.None);

        // It begins to wait on a thread of its own.
        await Task.Delay(300);
        server.Time.Advance(UpdateWatch.After - TimeSpan.FromSeconds(1));
        await Task.Delay(100);
        Assert.Empty(server.Asked);
        Assert.NotNull(server.Here);

        server.Time.Advance(TimeSpan.FromSeconds(1));
        await Until(() => server.Updates.Current.State == UpdateStates.Current);

        // The setup of the version that runs has done its work.
        Assert.Null(server.Here);

        await Advance(server, UpdateWatch.Every, 2);

        // Not when the user does not want it; it goes on when he does again.
        await server.SetAsync(new UpdateSettingsPatch(Automatic: false));
        server.Time.Advance(UpdateWatch.Every);
        await Task.Delay(200);
        Assert.Equal(2, server.Asked.Count);
        await server.SetAsync(new UpdateSettingsPatch(Automatic: true));
        await Advance(server, UpdateWatch.Every, 3);

        await watch.StopAsync(CancellationToken.None);

        static async Task Advance(UpdateServer server, TimeSpan time, int asked)
        {
            // The wait may begin a moment after the answer is there.
            await Task.Delay(100);
            server.Time.Advance(time);
            await Until(() => server.Asked.Count == asked);
        }
    }

    [Fact]
    public async Task What_the_last_update_left_goes_also_where_nobody_looks_for_the_next()
    {
        using var server = new UpdateServer("2.1.0.0");
        await server.SetAsync(new UpdateSettingsPatch(Automatic: false));
        server.Create(new Version(2, 1, 0, 0)).Dispose();
        using var watch = Watch(server);
        await watch.StartAsync(CancellationToken.None);
        await Task.Delay(300);

        server.Time.Advance(UpdateWatch.After);

        await Until(() => server.Here is null);
        Assert.Empty(server.Asked);
    }

    private static UpdateWatch Watch(UpdateServer server) => new(server.Updates, server, server.Settings, NullLogger<UpdateWatch>.Instance, server.Time);

    private static async Task Until(Func<bool> so)
    {
        for (var waited = 0; !so(); waited++)
        {
            Assert.True(waited < 500, "It did not happen.");
            await Task.Delay(20);
        }
    }

    /// <summary>A stream that does not say how long it is, as an answer in pieces does.</summary>
    private sealed class Unmeasured(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }

    /// <summary>A stream whose connection is gone.</summary>
    private sealed class Broken : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("The connection was closed.");
    }

    /// <summary>A stream that stops in the middle until somebody loses patience.</summary>
    private sealed class Gate(byte[] content) : MemoryStream(content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position > 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, 1000)], cancellationToken);
        }
    }
}
