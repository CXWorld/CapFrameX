using System.Buffers;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using CapFrameX.Service.Application.Settings;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Updates;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;

namespace CapFrameX.Service.Application.Updates;

/// <summary>Something about updates that cannot be done now. The message says why, for a user.</summary>
/// <param name="message">Why.</param>
public sealed class UpdateRefusedException(string message) : Exception(message);

/// <summary>
/// Updates of CapFrameX by itself: what there is, fetching it, and running it when the user says so.
/// </summary>
/// <remarks>
/// <para>
/// Three steps, and the user asks for the second and the third: looking may happen by itself (<see cref="UpdateWatch"/>). The rules for what may be
/// installed are 1.9's: from the update server alone, with the checksum of its list, signed by CapFrameX' publisher, and of the version it was
/// announced as (<see cref="IUpdateInstaller"/>). The arguments the list names for 1.x' packages are not used: how a setup is run is this service's to say.
/// </para>
/// <para>Nothing about the user or the PC is sent, and nothing at all before somebody or <see cref="UpdateWatch"/> looks for the first time.</para>
/// <para>
/// Not every network reaches the server: its host filters whole ones abroad and does not lift that. So it is told whether the last look had an answer
/// (<see cref="UpdatesDto.ServerReachable"/>), and the page names other places to download from while it had none. Nothing is sent to find that out but the
/// request for the list.
/// </para>
/// </remarks>
public sealed class AppUpdates : IDisposable
{
    /// <summary>The list of releases, the one 1.9 reads. Not a setting: whoever changes those is not asked who may replace an administrator's program.</summary>
    public static readonly Uri Address = new("https://updates.capframex.com/api/v2/releases");

    private const int LargestList = 2 << 20;
    private static readonly TimeSpan ListPatience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DownloadPatience = TimeSpan.FromMinutes(60);

    private readonly IUpdateInstaller _installer;
    private readonly SettingsStore _settings;
    private readonly IBridgeEventPublisher _events;
    private readonly ILogger<AppUpdates> _logger;
    private readonly Func<string?> _busy;
    private readonly TimeProvider _time;
    private readonly Lazy<HttpClient> _http;
    private readonly Version _installed;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Lock _gate = new();

    private IReadOnlyList<UpdateRelease> _releases = [];
    private UpdateRelease? _release;
    private string _state = UpdateStates.Unknown;
    private string? _detail;
    private int? _percent;
    private DateTimeOffset? _checkedAt;
    private bool? _reachable;
    private CancellationTokenSource? _download;

    /// <summary>Creates it. Nothing is asked of anybody yet.</summary>
    /// <param name="installer">Runs a package, where that is possible.</param>
    /// <param name="settings">Whether betas are wanted.</param>
    /// <param name="events">Hears of every change.</param>
    /// <param name="logger">Hears what was refused and why.</param>
    /// <param name="busy">Why this is no moment to end the service, or <c>null</c>.</param>
    /// <param name="server">The way to the server; the network's when left out.</param>
    /// <param name="installed">The version that runs; this assembly's when left out.</param>
    /// <param name="time">The clock.</param>
    public AppUpdates(
        IUpdateInstaller installer, SettingsStore settings, IBridgeEventPublisher events, ILogger<AppUpdates> logger, Func<string?>? busy = null,
        HttpMessageHandler? server = null, Version? installed = null, TimeProvider? time = null)
    {
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _busy = busy ?? (() => null);
        _time = time ?? TimeProvider.System;
        _installed = installed ?? typeof(AppUpdates).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);

        // It goes nowhere but to the server it was told: an answer that sends it elsewhere is an error.
        _http = new(() =>
        {
            var client = new HttpClient(server ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CX_Client", "2"));

            return client;
        });
    }

    /// <summary>How it is.</summary>
    public UpdatesDto Current
    {
        get
        {
            lock (_gate)
            {
                return _installer.Availability is { IsAvailable: false, Reason: var reason }
                    ? new UpdatesDto(UpdateStates.Unavailable, _installed.ToString(), reason)
                    : new UpdatesDto(
                        _state,
                        _installed.ToString(),
                        _detail,
                        _release?.Describe(_installed),
                        _percent,
                        _checkedAt,
                        [.. _releases.Where(release => release.Version != _installed).Select(release => release.Describe(_installed))],
                        _reachable);
            }
        }
    }

    /// <summary>Removes the package of the version that runs: its setup has done its work.</summary>
    internal void Tidy()
    {
        if (_installer.Availability.IsAvailable)
        {
            Clear(_installed);
        }
    }

    /// <summary>Reads the list of releases. While something else is going on it only says how that is.</summary>
    /// <param name="cancellationToken">Cancels the look.</param>
    public async Task<UpdatesDto> CheckAsync(CancellationToken cancellationToken = default)
    {
        RequireAvailable();

        if (!await _one.WaitAsync(0, CancellationToken.None))
        {
            return Current;
        }

        UpdateRelease? here = null;

        try
        {
            if (Is(UpdateStates.Installing))
            {
                return Current;
            }

            here = Is(UpdateStates.Ready) ? _release : null;
            Say(UpdateStates.Checking, null, null);
            var releases = await ReadListAsync(cancellationToken);

            lock (_gate)
            {
                _releases = releases;
                _checkedAt = _time.GetUtcNow();
                _reachable = true;
            }

            // An older version that waits is one somebody chose; it is not taken from them because a day has passed.
            return Offer(here is not null && here.Version < _installed && releases.Any(release => release.Version == here.Version) ? here : Newest(releases));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Say(here is null ? UpdateStates.Unknown : UpdateStates.Ready, here, null);

            throw;
        }
        catch (Exception exception) when (IsOfTheServer(exception))
        {
            _logger.LogWarning(exception, "The list of releases could not be read from '{Address}'.", Address);

            lock (_gate)
            {
                // What came and was refused came from the server all the same.
                _reachable = exception is InvalidDataException;
            }

            // What is here already can be installed all the same.
            return here is null
                ? Say(UpdateStates.Failed, null, exception is InvalidDataException ? exception.Message : "The update server could not be reached.")
                : Say(UpdateStates.Ready, here, null);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Begins to fetch a release, and does not wait for it.</summary>
    /// <param name="version">Its version, one of the list's.</param>
    /// <returns>How it is then, and the fetching itself.</returns>
    /// <exception cref="UpdateRefusedException">There is no such release, or something else is going on.</exception>
    public (UpdatesDto Now, Task Done) Download(string? version)
    {
        RequireAvailable();
        UpdateRelease release;

        lock (_gate)
        {
            release = _releases.FirstOrDefault(one => one.Version.ToString(4) == version && one.Version != _installed)
                ?? throw new UpdateRefusedException("The update server does not list that version. Check for updates and try again.");
        }

        if (!_one.Wait(0))
        {
            throw new UpdateRefusedException("Something else is still going on with updates.");
        }

        if (Is(UpdateStates.Installing))
        {
            _one.Release();

            throw new UpdateRefusedException("An update is being installed.");
        }

        // Two of them, so that one who stops it and a server that does not get done can be told apart.
        var stopped = new CancellationTokenSource();
        var over = new CancellationTokenSource(DownloadPatience, _time);

        lock (_gate)
        {
            _download = stopped;
        }

        var now = Say(UpdateStates.Downloading, release, null, 0);

        return (now, Task.Run(() => FetchAsync(release, stopped, over), CancellationToken.None));
    }

    /// <summary>Stops fetching. What has come so far goes.</summary>
    public UpdatesDto Cancel()
    {
        lock (_gate)
        {
            _download?.Cancel();
        }

        return Current;
    }

    /// <summary>Runs the setup of the release that is here, which ends this service.</summary>
    /// <param name="version">Its version, so that nobody installs another than he sees.</param>
    /// <exception cref="UpdateRefusedException">It is not here, or this is no moment for it.</exception>
    public UpdatesDto Install(string? version)
    {
        RequireAvailable();
        UpdateRelease release;

        lock (_gate)
        {
            if (_state != UpdateStates.Ready || _release is null || _release.Version.ToString(4) != version)
            {
                throw new UpdateRefusedException("That version has not been downloaded.");
            }

            release = _release;
        }

        if (_busy() is { } busy)
        {
            throw new UpdateRefusedException(busy);
        }

        if (!_one.Wait(0))
        {
            throw new UpdateRefusedException("Something else is still going on with updates.");
        }

        try
        {
            var older = release.Version < _installed;
            _logger.LogInformation("The setup of CapFrameX {Version} is started; {Installed} runs.", release.Version, _installed);
            var ended = _installer.InstallAsync(release.Version, release.Sha256, older);
            var now = Say(UpdateStates.Installing, release, null);
            _ = AfterwardsAsync(ended, release);

            return now;
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogWarning(exception, "The setup of CapFrameX {Version} was not started.", release.Version);
            Offer(release, exception.Message);

            throw new UpdateRefusedException(exception.Message);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Cancel();

        if (_http.IsValueCreated)
        {
            _http.Value.Dispose();
        }
    }

    /// <summary>Still here when the setup has ended: nothing was replaced.</summary>
    private async Task AfterwardsAsync(Task<string> ended, UpdateRelease release)
    {
        string problem;

        try
        {
            problem = await ended;
        }
        catch (InvalidOperationException exception)
        {
            problem = exception.Message;
        }

        _logger.LogWarning("CapFrameX {Version} was not installed: {Problem}", release.Version, problem);
        Offer(release, problem);
    }

    private async Task FetchAsync(UpdateRelease release, CancellationTokenSource stopped, CancellationTokenSource over)
    {
        try
        {
            using var end = CancellationTokenSource.CreateLinkedTokenSource(stopped.Token, over.Token);
            var sha256 = await FetchAsync(release, end.Token);

            if (sha256 != release.Sha256)
            {
                throw new InvalidDataException("What was downloaded is not what the update server announced.");
            }

            if (_installer.Check(release.Version, release.Sha256) is { } problem)
            {
                throw new InvalidDataException(problem);
            }

            _logger.LogInformation("CapFrameX {Version} is downloaded and genuine.", release.Version);
            Say(UpdateStates.Ready, release, null);
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            Clear();
            Say(UpdateStates.Available, release, null);
        }
        catch (OperationCanceledException exception)
        {
            _logger.LogWarning(exception, "CapFrameX {Version} could not be downloaded within {Patience}.", release.Version, DownloadPatience);
            Clear();
            Say(UpdateStates.Failed, release, "The update could not be downloaded.");
        }
        catch (Exception exception) when (IsOfTheServer(exception) || exception is UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "CapFrameX {Version} could not be downloaded.", release.Version);
            Clear();
            Say(UpdateStates.Failed, release, exception is HttpRequestException ? "The update could not be downloaded." : exception.Message);
        }
        finally
        {
            lock (_gate)
            {
                _download = null;
            }

            stopped.Dispose();
            over.Dispose();
            _one.Release();
        }
    }

    private async Task<string> FetchAsync(UpdateRelease release, CancellationToken cancellationToken)
    {
        using var answer = await _http.Value.GetAsync(release.Package, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        answer.EnsureSuccessStatusCode();

        if (!UpdateCatalog.IsOf(Address, answer.RequestMessage?.RequestUri) || answer.Content.Headers.ContentLength is { } announced && announced != release.Size)
        {
            throw new InvalidDataException("What the update server sends is not what it announced.");
        }

        await using var source = await answer.Content.ReadAsStreamAsync(cancellationToken);
        await using var target = _installer.Create(release.Version);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 17);
        var here = 0L;
        var said = 0;

        try
        {
            int read;

            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                here += read;

                if (here > release.Size)
                {
                    throw new InvalidDataException("What the update server sends is not what it announced.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                hash.AppendData(buffer, 0, read);
                var percent = (int)(100 * here / release.Size);

                if (percent != said)
                {
                    Say(UpdateStates.Downloading, release, null, said = percent);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        // One that broke off has another checksum as well; this says it better.
        return here == release.Size ? Convert.ToHexStringLower(hash.GetHashAndReset()) : throw new InvalidDataException("The download broke off.");
    }

    private async Task<IReadOnlyList<UpdateRelease>> ReadListAsync(CancellationToken cancellationToken)
    {
        using var over = new CancellationTokenSource(ListPatience, _time);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, over.Token);

        try
        {
            using var answer = await _http.Value.GetAsync(Address, HttpCompletionOption.ResponseHeadersRead, patience.Token);
            answer.EnsureSuccessStatusCode();
            await using var source = await answer.Content.ReadAsStreamAsync(patience.Token);
            var buffer = new byte[LargestList + 1];
            var length = await source.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, patience.Token);

            return length > LargestList
                ? throw new InvalidDataException("The update server sent a list this version cannot read.")
                : UpdateCatalog.Read(buffer.AsMemory(0, length), Address, problem => _logger.LogWarning("Left out of the list of releases. {Problem}", problem));
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The update server does not answer.", exception);
        }
    }

    /// <summary>The newest release there is for this user: a beta only for those who want one, or have one.</summary>
    private UpdateRelease? Newest(IReadOnlyList<UpdateRelease> releases)
    {
        var betas = _settings.Current.Updates is { Betas: true } || releases.Any(release => release.Version == _installed && release.Beta);

        return releases.FirstOrDefault(release => release.Version > _installed && (betas || !release.Beta));
    }

    /// <summary>What can be done with a release: install it where it is here already, else download it.</summary>
    private UpdatesDto Offer(UpdateRelease? release, string? detail = null)
    {
        if (release is null)
        {
            Clear();

            return Say(UpdateStates.Current, null, detail);
        }

        return Say(_installer.Check(release.Version, release.Sha256) is null ? UpdateStates.Ready : UpdateStates.Available, release, detail);
    }

    private UpdatesDto Say(string state, UpdateRelease? release, string? detail, int? percent = null)
    {
        UpdatesDto now;

        lock (_gate)
        {
            (_state, _release, _detail, _percent) = (state, release, detail, percent);
            now = Current;
        }

        _events.Publish(BridgeEventTypes.UpdatesChanged, now);

        return now;
    }

    private bool Is(string state)
    {
        lock (_gate)
        {
            return _state == state;
        }
    }

    private void Clear(Version? only = null)
    {
        try
        {
            _installer.Clear(only);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "What was left of a download could not be removed.");
        }
    }

    private void RequireAvailable()
    {
        if (_installer.Availability is { IsAvailable: false, Reason: var reason })
        {
            throw new UpdateRefusedException(reason ?? "CapFrameX does not update itself here.");
        }
    }

    private static bool IsOfTheServer(Exception exception) => exception is HttpRequestException or IOException or InvalidDataException;
}
