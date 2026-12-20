using System.Text.Json;
using CapFrameX.Service.Application.Overlay;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Overlay;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Core.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CapFrameX.Service.OverlayEditor;

/// <summary>The editing sessions of the service: one per profile that is open, whoever has it open.</summary>
/// <param name="profiles">The user's designs.</param>
/// <param name="presets">The shipped ones, to tell them from designs there are not.</param>
/// <param name="events">Where a change is announced.</param>
/// <param name="renderer">The host's renderer; <c>null</c> where it registered none.</param>
/// <param name="sources">What a tile can read; <c>null</c> where the host does not say.</param>
/// <param name="overlay">The overlay, which shows a saved design at once; <c>null</c> without one.</param>
/// <param name="paths">Where unsaved edits are kept over an end of the service; <c>null</c> where nothing keeps them.</param>
/// <param name="logger">Records unsaved edits that cannot be kept or read.</param>
internal sealed class OverlayEditorSessions(
    OverlayProfiles profiles,
    OverlayPresets presets,
    IBridgeEventPublisher events,
    IOverlayPreviewRenderer? renderer = null,
    OverlaySources? sources = null,
    OverlayCoordinator? overlay = null,
    IAppPaths? paths = null,
    ILogger<OverlayEditorSessions>? logger = null) : IOverlayEditor, IDisposable
{
    /// <summary>How many designs may be open. The one untouched for the longest makes room, unless it has unsaved edits.</summary>
    internal const int MaximumSessions = 8;

    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly DesignTemplates _templates = new(renderer);

    // With the revision of the profile each one was opened from or saved to.
    private readonly List<(EditingSession Session, string Base)> _sessions = [];

    private readonly ILogger _logger = logger ?? NullLogger<OverlayEditorSessions>.Instance;

    private readonly DraftStore? _drafts = paths is null ? null : new DraftStore(paths, logger ?? NullLogger<OverlayEditorSessions>.Instance);

    private bool _resumed;

    /// <inheritdoc />
    public async Task<IReadOnlyList<OverlayEditorSummaryDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            await ResumeAsync();

            return [.. _sessions.Select(open => new OverlayEditorSummaryDto(open.Session.Id, open.Session.ProfileId, open.Session.Dirty))];
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<OverlayTemplateDto> Templates => DesignTemplates.All;

    /// <inheritdoc />
    public Task<OverlayTemplate?> TemplateAsync(string id, CancellationToken cancellationToken = default) => _templates.FindAsync(id, cancellationToken);

    /// <inheritdoc />
    public async Task<OverlayEditorOutcome<OverlayEditorDto>> OpenAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            await ResumeAsync();

            var stored = profiles.Get(profileId);

            if (stored.Profile is not { } profile)
            {
                return stored.Status != OverlayProfileStatus.NotFound ? new(OverlayEditorStatus.Failed, Error: stored.Error)
                    : presets.Find(profileId) is null ? new(OverlayEditorStatus.NotFound, Error: $"There is no overlay '{profileId}'.")
                    : Refused("A shipped design stays as it is. Copy it to your overlays first.");
            }

            if (_sessions.FindIndex(open => open.Session.ProfileId == profileId) is var at and >= 0)
            {
                if (_sessions[at].Session.Dirty || _sessions[at].Base == profile.Revision)
                {
                    return Done(_sessions[at].Session);
                }

                // One without edits makes way for what the profile is now.
                End(at);
            }

            if (_sessions.Count >= MaximumSessions)
            {
                var idle = _sessions.FindIndex(open => !open.Session.Dirty);

                if (idle < 0)
                {
                    return Refused($"{MaximumSessions} designs with unsaved edits are open. Save or discard one of them first.");
                }

                End(idle);
            }

            var design = profile.Design.GetRawText();
            var session = await EditingSession.OpenAsync(profileId, design, renderer, await SensorsForAsync(design, cancellationToken), cancellationToken);

            _sessions.Add((session, profile.Revision));

            return Done(session);
        }
        catch (EditRefusedException exception)
        {
            return Refused(exception.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public Task<OverlayEditorOutcome<OverlayEditorDto>> GetAsync(string id, CancellationToken cancellationToken = default) =>
        WithAsync(id, null, (session, _) => Task.FromResult(Done(session)), cancellationToken);

    /// <inheritdoc />
    public Task<OverlayEditorOutcome<OverlayEditorDto>> EditAsync(string id, OverlayEditRequest request, CancellationToken cancellationToken = default) =>
        WithAsync(id, request.Revision, async (session, _) =>
        {
            if (request.Operations is not { Count: > 0 })
            {
                return Refused("The edit has no operation.");
            }

            var revision = session.Revision;

            // Only what changes a reading needs to know this PC, whose sensors may take seconds the first time.
            if (sources is not null && EditingSession.NeedsSources(request.Operations))
            {
                session.SetSources(await sources.GetAsync(cancellationToken));
            }

            foreach (var other in EditingSession.OthersIn(request.Operations))
            {
                var text = TextOf(other);

                await session.AddOtherAsync(other, EditingSession.LayOut(text, await SensorsForAsync(text, cancellationToken)), cancellationToken);
            }

            if (await session.EditAsync(request.Operations, request.Continues, cancellationToken) is { } reason)
            {
                return Refused(reason);
            }

            if (session.Revision != revision)
            {
                Keep(session);
                Announce(session);
            }

            return Done(session);
        }, cancellationToken);

    /// <inheritdoc />
    public Task<OverlayEditorOutcome<OverlayEditorDto>> StepAsync(string id, int revision, bool forward, CancellationToken cancellationToken = default) =>
        WithAsync(id, revision, async (session, _) =>
        {
            if (await session.StepAsync(forward, cancellationToken))
            {
                Keep(session);
                Announce(session);
            }

            return Done(session);
        }, cancellationToken);

    /// <inheritdoc />
    public Task<OverlayEditorOutcome<OverlaySnapDto>> SnapAsync(string id, OverlaySnapRequest request, CancellationToken cancellationToken = default) =>
        WithAsync(id, null, async (session, _) =>
        {
            if (sources is not null && session.NeedsSourcesFor(request))
            {
                session.SetSources(await sources.GetAsync(cancellationToken));
            }

            return new OverlayEditorOutcome<OverlaySnapDto>(OverlayEditorStatus.Ok, session.Snap(request));
        }, cancellationToken);

    /// <inheritdoc />
    public Task<OverlayEditorOutcome<OverlayEditorDto>> SaveAsync(string id, SaveOverlayEditorRequest request, CancellationToken cancellationToken = default) =>
        WithAsync(id, request.Revision, async (session, at) =>
        {
            var stored = profiles.Get(session.ProfileId);

            if (stored.Profile is not { } profile)
            {
                return stored.Status == OverlayProfileStatus.NotFound
                    ? new(OverlayEditorStatus.NotFound, Error: "The overlay was deleted meanwhile.")
                    : new(OverlayEditorStatus.Failed, Error: stored.Error);
            }

            // A profile that only got another name keeps that name.
            if (profile.Revision != _sessions[at].Base && !request.Overwrite && !OnlyRenamed(profile, session))
            {
                return new(OverlayEditorStatus.Conflict, Error: $"{profile.Name} was changed elsewhere meanwhile. Saving writes over that change.");
            }

            using var design = JsonDocument.Parse(EditingSession.Renamed(session.JsonToSave, profile.Name));
            var saved = profiles.Update(session.ProfileId, new UpdateOverlayProfileRequest(Design: design.RootElement, ExpectedRevision: profile.Revision));

            if (saved.Profile is not { } written)
            {
                return new(saved.Status == OverlayProfileStatus.Conflict ? OverlayEditorStatus.Conflict : OverlayEditorStatus.Failed, Error: saved.Error);
            }

            session.MarkSaved(profile.Name);
            _sessions[at] = (session, written.Revision);
            Keep(session);
            Announce(session);

            if (overlay is not null)
            {
                await overlay.FollowProfileAsync(session.ProfileId);
            }

            return Done(session);
        }, cancellationToken);

    /// <inheritdoc />
    public async Task<OverlayEditorOutcome<OverlayContentsDto>> ContentsAsync(string overlayId, CancellationToken cancellationToken = default)
    {
        try
        {
            var text = TextOf(overlayId);
            var session = await EditingSession.OpenAsync(overlayId, text, renderer, await SensorsForAsync(text, cancellationToken), cancellationToken);

            return new(OverlayEditorStatus.Ok, session.Contents());
        }
        catch (EditRefusedException exception)
        {
            return new(presets.Find(overlayId) is null && profiles.Get(overlayId).Status == OverlayProfileStatus.NotFound
                ? OverlayEditorStatus.NotFound
                : OverlayEditorStatus.Refused, Error: exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<OverlayFit?> FitAsync(string json, CancellationToken cancellationToken = default)
    {
        // No session is asked or changed, so nobody has to wait for the sensors.
        if (sources is null || await sources.HardwareAsync(cancellationToken) is not { Sensors.Count: > 0 } hardware)
        {
            return null;
        }

        try
        {
            return EditingSession.Fit(json, hardware);
        }
        catch (EditRefusedException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<bool> CloseAsync(string id)
    {
        await _gate.WaitAsync();

        try
        {
            await ResumeAsync();

            var at = Find(id);

            if (at >= 0)
            {
                End(at);
            }

            return at >= 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task ForgetAsync(string profileId)
    {
        await _gate.WaitAsync();

        try
        {
            if (_sessions.FindIndex(open => open.Session.ProfileId == profileId) is var at and >= 0)
            {
                End(at);
            }
            else
            {
                _drafts?.Delete(profileId);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<OverlayDesign?> DesignAsync(string id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            await ResumeAsync();

            return Find(id) is var at and >= 0 ? _sessions[at].Session.Design : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    /// <summary>A design of the user's or a shipped one, as it was saved.</summary>
    private string TextOf(string overlayId) =>
        profiles.Get(overlayId).Profile?.Design.GetRawText()
        ?? presets.Read(overlayId)
        ?? throw new EditRefusedException($"There is no overlay '{overlayId}'.");

    /// <summary>The sensors for a design with groups of cores. Any other one waits for nothing: the first answer may take seconds.</summary>
    private async Task<IReadOnlyList<SensorDescriptor>> SensorsForAsync(string json, CancellationToken cancellationToken = default) =>
        sources is not null && EditingSession.NeedsCores(json) ? (await sources.HardwareAsync(cancellationToken)).Sensors : [];

    private static bool OnlyRenamed(OverlayProfileDto profile, EditingSession session)
    {
        try
        {
            return EditingSession.Renamed(session.SavedJson, profile.Name) == EditingSession.Renamed(profile.Design.GetRawText(), profile.Name);
        }
        catch (Exception exception) when (exception is FormatException or EditRefusedException)
        {
            return false;
        }
    }

    private async Task<OverlayEditorOutcome<T>> WithAsync<T>(
        string id,
        int? revision,
        Func<EditingSession, int, Task<OverlayEditorOutcome<T>>> work,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            await ResumeAsync();

            var at = Find(id);

            if (at < 0)
            {
                return new(OverlayEditorStatus.NotFound, Error: "The design is not being edited any more.");
            }

            var open = _sessions[at];

            if (revision is { } expected && expected != open.Session.Revision)
            {
                return new(OverlayEditorStatus.Conflict, Error: "The design was edited in another window meanwhile.");
            }

            // The session used last is the last one to make room.
            _sessions.RemoveAt(at);
            _sessions.Add(open);

            return await work(open.Session, _sessions.Count - 1);
        }
        catch (EditRefusedException exception)
        {
            return new(OverlayEditorStatus.Refused, Error: exception.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private int Find(string id) => _sessions.FindIndex(open => open.Session.Id == id);

    private void End(int at)
    {
        var session = _sessions[at].Session;

        _sessions.RemoveAt(at);
        _drafts?.Delete(session.ProfileId);
        events.Publish(BridgeEventTypes.OverlayEditorChanged, new OverlayEditorChangedDto(session.Id, null));
    }

    /// <summary>Keeps what is not saved of a session, or forgets it once all of it is. Under the gate.</summary>
    private void Keep(EditingSession session)
    {
        if (session.Dirty)
        {
            _drafts?.Write(session.ProfileId, new Draft(session.Id, session.Revision, _sessions[Find(session.Id)].Base, session.SavedFingerprint, session.Json));
        }
        else
        {
            _drafts?.Delete(session.ProfileId);
        }
    }

    /// <summary>
    /// Opens what the service had open with unsaved edits when it ended, before anybody asks for a session. Under the gate.
    /// </summary>
    private async Task ResumeAsync()
    {
        if (_resumed || _drafts is null)
        {
            return;
        }

        foreach (var (profileId, draft) in _drafts.Read().Take(MaximumSessions))
        {
            var stored = profiles.Get(profileId);

            if (stored.Profile is not { } profile)
            {
                if (stored.Status == OverlayProfileStatus.NotFound)
                {
                    _logger.LogInformation("Overlay editor: the design '{Profile}' is gone, and its unsaved edits with it.", profileId);
                    _drafts.Delete(profileId);
                }

                continue;
            }

            try
            {
                var saved = profile.Design.GetRawText();
                var same = profile.Revision == draft.Base || IsTheSame(saved, draft);
                var session = await EditingSession.ResumeAsync(profileId, draft, same ? saved : null, renderer, await SensorsForAsync(draft.Design));

                // An end between saving and forgetting leaves edits that are saved.
                if (session.Dirty)
                {
                    _sessions.Add((session, same ? profile.Revision : draft.Base));
                }
                else
                {
                    _drafts.Delete(profileId);
                }
            }
            catch (Exception exception) when (exception is EditRefusedException or FormatException)
            {
                _logger.LogWarning("Overlay editor: the unsaved edits of '{Profile}' cannot be opened any more and are now '{File}': {Reason}", profileId, _drafts.PutAside(profileId), exception.Message);
            }
        }

        _resumed = true;
    }

    /// <summary>Whether a profile has the design the edits were made from, under whatever name. One the editor does not open is another one.</summary>
    private static bool IsTheSame(string saved, Draft draft)
    {
        try
        {
            return EditingSession.Fingerprint(saved) == draft.Saved;
        }
        catch (Exception exception) when (exception is EditRefusedException or FormatException)
        {
            return false;
        }
    }

    private void Announce(EditingSession session) =>
        events.Publish(BridgeEventTypes.OverlayEditorChanged, new OverlayEditorChangedDto(session.Id, session.Revision));

    private static OverlayEditorOutcome<OverlayEditorDto> Done(EditingSession session) => new(OverlayEditorStatus.Ok, session.Describe());

    private static OverlayEditorOutcome<OverlayEditorDto> Refused(string reason) => new(OverlayEditorStatus.Refused, Error: reason);
}
