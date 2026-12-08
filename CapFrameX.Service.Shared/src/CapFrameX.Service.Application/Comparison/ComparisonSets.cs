using System.Text.Json;
using CapFrameX.Service.Application.Records;
using CapFrameX.Service.Contracts.Bridge;
using CapFrameX.Service.Contracts.Comparison;
using CapFrameX.Service.Contracts.Records;
using CapFrameX.Service.Core.Bridge;
using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace CapFrameX.Service.Application.Comparison;

/// <summary>How a change to the saved sets ended.</summary>
public enum ComparisonOutcomeStatus
{
    /// <summary>Done.</summary>
    Ok,

    /// <summary>There is no such set.</summary>
    NotFound,

    /// <summary>What was sent cannot be a set; the error says why.</summary>
    Invalid,

    /// <summary>Another set has the name, or the set was saved meanwhile.</summary>
    Conflict,
}

/// <summary>The answer to a request about the saved sets.</summary>
/// <typeparam name="T">What a success carries.</typeparam>
/// <param name="Status">How it ended.</param>
/// <param name="Value">What it produced, on success.</param>
/// <param name="Error">Why it did not succeed, in a sentence the user can read.</param>
public sealed record ComparisonOutcome<T>(ComparisonOutcomeStatus Status, T? Value = default, string? Error = null)
{
    /// <summary>Whether it succeeded.</summary>
    public bool IsSuccess => Status == ComparisonOutcomeStatus.Ok;

    public static ComparisonOutcome<T> Ok(T value) => new(ComparisonOutcomeStatus.Ok, value);

    public static ComparisonOutcome<T> NotFound() => new(ComparisonOutcomeStatus.NotFound, Error: "There is no comparison set with this id.");

    public static ComparisonOutcome<T> Invalid(string? error) => new(ComparisonOutcomeStatus.Invalid, Error: error);

    public static ComparisonOutcome<T> Conflict(string error) => new(ComparisonOutcomeStatus.Conflict, Error: error);
}

/// <summary>
/// The comparisons the user saved: list, read, create, change, copy and delete them.
/// </summary>
/// <remarks>
/// A set is a name, its records in their order, and how the comparison view showed them - never
/// their numbers, which the view asks the analysis for again whenever a set is opened. Every
/// change happens in one transaction and is announced as <c>comparisons.changed</c>, so a second
/// window lists the same sets.
///
/// A record the library no longer has stays in the sets that name it: the item is kept, read back
/// with no record (<see cref="ComparisonSetItemDto.Record"/> is <c>null</c>) and counted as missing,
/// so the user sees which capture is gone - its caption - and decides whether to take it out.
/// </remarks>
/// <param name="context">The service database.</param>
/// <param name="events">Where changes are announced.</param>
/// <param name="time">The clock the timestamps come from.</param>
public sealed class ComparisonSets(CapFrameXDbContext context, IBridgeEventPublisher events, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Every set, A to Z by name.</summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    public async Task<IReadOnlyList<ComparisonSetSummaryDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var sets = await context.ComparisonSets
            .AsNoTracking()
            .Include(set => set.Items)
            .OrderBy(set => set.Name)
            .ToListAsync(cancellationToken);

        var known = await KnownRecordsAsync(sets.SelectMany(set => set.Items).Select(item => item.RecordId), cancellationToken);

        return [.. sets.Select(set => new ComparisonSetSummaryDto(
            set.Id,
            set.Name,
            set.Description,
            set.Items.Count,
            set.Items.Count(item => !known.Contains(item.RecordId)),
            set.Revision,
            Utc(set.CreatedAt),
            Utc(set.UpdatedAt)))];
    }

    /// <summary>One set, with its records as the library has them now.</summary>
    /// <param name="id">The set.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public async Task<ComparisonOutcome<ComparisonSetDto>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var set = await context.ComparisonSets
            .AsNoTracking()
            .Include(candidate => candidate.Items)
            .FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        return set is null ? ComparisonOutcome<ComparisonSetDto>.NotFound() : ComparisonOutcome<ComparisonSetDto>.Ok(await DescribeAsync(set, cancellationToken));
    }

    /// <summary>Saves a comparison as a new set.</summary>
    /// <param name="request">Its name, records and options.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    public async Task<ComparisonOutcome<ComparisonSetDto>> CreateAsync(
        CreateComparisonSetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = ComparisonSetRules.Name(request.Name, out var error);
        var description = ComparisonSetRules.Description(request.Description, out var descriptionError);
        var items = ComparisonSetRules.Items(request.Items, out var itemsError);
        var options = ComparisonSetRules.Options(request.Options, out var optionsError);

        if ((error ?? descriptionError ?? itemsError ?? optionsError) is { } refused)
        {
            return ComparisonOutcome<ComparisonSetDto>.Invalid(refused);
        }

        if (await NameTakenAsync(name!, except: null, cancellationToken))
        {
            return ComparisonOutcome<ComparisonSetDto>.Conflict(Taken(name!));
        }

        var now = time.GetUtcNow().UtcDateTime;
        var set = new ComparisonSet
        {
            Id = Guid.NewGuid(),
            Name = name!,
            Description = description,
            OptionsJson = JsonSerializer.Serialize(options, Json),
            CreatedAt = now,
            UpdatedAt = now,
            Items = Rows(items!),
        };

        context.ComparisonSets.Add(set);

        if (!await TrySaveAsync(cancellationToken))
        {
            return ComparisonOutcome<ComparisonSetDto>.Conflict(Taken(name!));
        }

        Announce(set.Id, "created");

        return ComparisonOutcome<ComparisonSetDto>.Ok(await DescribeAsync(set, cancellationToken));
    }

    /// <summary>Changes a set: what the request names, nothing else.</summary>
    /// <param name="id">The set.</param>
    /// <param name="request">What to change, and the revision it was changed from.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    public async Task<ComparisonOutcome<ComparisonSetDto>> UpdateAsync(
        Guid id,
        UpdateComparisonSetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? nameError = null;
        string? descriptionError = null;
        string? itemsError = null;
        string? optionsError = null;

        var name = request.Name is null ? null : ComparisonSetRules.Name(request.Name, out nameError);
        var description = request.Description is null ? null : ComparisonSetRules.Description(request.Description, out descriptionError);
        var items = request.Items is null ? null : ComparisonSetRules.Items(request.Items, out itemsError);
        var options = request.Options is null ? null : ComparisonSetRules.Options(request.Options, out optionsError);

        if ((nameError ?? descriptionError ?? itemsError ?? optionsError) is { } refused)
        {
            return ComparisonOutcome<ComparisonSetDto>.Invalid(refused);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var set = await context.ComparisonSets.Include(candidate => candidate.Items).FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (set is null)
        {
            return ComparisonOutcome<ComparisonSetDto>.NotFound();
        }

        if (request.ExpectedRevision is { } expected && expected != set.Revision)
        {
            return ComparisonOutcome<ComparisonSetDto>.Conflict(
                $"\"{set.Name}\" was saved meanwhile, perhaps in another window. Open it again to see what changed, or save this comparison as a new set.");
        }

        if (name is not null && await NameTakenAsync(name, except: id, cancellationToken))
        {
            return ComparisonOutcome<ComparisonSetDto>.Conflict(Taken(name));
        }

        set.Name = name ?? set.Name;

        if (request.Description is not null)
        {
            set.Description = description;
        }

        if (options is not null)
        {
            set.OptionsJson = JsonSerializer.Serialize(options, Json);
        }

        if (items is not null)
        {
            // The old order goes first, in a save of its own inside the transaction: a new item
            // takes the place of an old one, and the database would see two at one position.
            context.ComparisonSetItems.RemoveRange(set.Items);
            await context.SaveChangesAsync(cancellationToken);

            set.Items = Rows(items, set.Id);
            context.ComparisonSetItems.AddRange(set.Items);
        }

        set.Revision++;
        set.UpdatedAt = time.GetUtcNow().UtcDateTime;

        if (!await TrySaveAsync(cancellationToken))
        {
            return ComparisonOutcome<ComparisonSetDto>.Conflict(Taken(set.Name));
        }

        await transaction.CommitAsync(cancellationToken);
        Announce(set.Id, "updated");

        return ComparisonOutcome<ComparisonSetDto>.Ok(await DescribeAsync(set, cancellationToken));
    }

    /// <summary>Copies a set - records, names and options - under another name.</summary>
    /// <param name="id">The set to copy.</param>
    /// <param name="request">The copy's name.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    public async Task<ComparisonOutcome<ComparisonSetDto>> DuplicateAsync(
        Guid id,
        DuplicateComparisonSetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = ComparisonSetRules.Name(request.Name, out var error);

        if (error is not null)
        {
            return ComparisonOutcome<ComparisonSetDto>.Invalid(error);
        }

        var original = await context.ComparisonSets
            .AsNoTracking()
            .Include(candidate => candidate.Items)
            .FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (original is null)
        {
            return ComparisonOutcome<ComparisonSetDto>.NotFound();
        }

        if (await NameTakenAsync(name!, except: null, cancellationToken))
        {
            return ComparisonOutcome<ComparisonSetDto>.Conflict(Taken(name!));
        }

        var now = time.GetUtcNow().UtcDateTime;
        var copy = new ComparisonSet
        {
            Id = Guid.NewGuid(),
            Name = name!,
            Description = original.Description,
            SchemaVersion = original.SchemaVersion,
            OptionsJson = original.OptionsJson,
            CreatedAt = now,
            UpdatedAt = now,
            Items = Rows(original.Items.OrderBy(item => item.Position).Select(item => new ComparisonSetItemRequest(item.RecordId, item.Label, item.Caption)).ToList()),
        };

        context.ComparisonSets.Add(copy);

        if (!await TrySaveAsync(cancellationToken))
        {
            return ComparisonOutcome<ComparisonSetDto>.Conflict(Taken(name!));
        }

        Announce(copy.Id, "created");

        return ComparisonOutcome<ComparisonSetDto>.Ok(await DescribeAsync(copy, cancellationToken));
    }

    /// <summary>Deletes a set. Its records stay in the library.</summary>
    /// <param name="id">The set.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    public async Task<ComparisonOutcome<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var set = await context.ComparisonSets.FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (set is null)
        {
            return ComparisonOutcome<bool>.NotFound();
        }

        context.ComparisonSets.Remove(set);
        await context.SaveChangesAsync(cancellationToken);
        Announce(id, "deleted");

        return ComparisonOutcome<bool>.Ok(true);
    }

    private async Task<ComparisonSetDto> DescribeAsync(ComparisonSet set, CancellationToken cancellationToken)
    {
        var items = set.Items.OrderBy(item => item.Position).ToList();
        var ids = items.Select(item => item.RecordId).ToList();
        var records = await context.Sessions
            .AsNoTracking()
            .Where(record => ids.Contains(record.Id))
            .ToDictionaryAsync(record => record.Id, cancellationToken);

        return new ComparisonSetDto(
            set.Id,
            set.Name,
            set.Description,
            set.Revision,
            Utc(set.CreatedAt),
            Utc(set.UpdatedAt),
            ReadOptions(set.OptionsJson),
            [.. items.Select(item => new ComparisonSetItemDto(
                item.RecordId,
                item.Position,
                item.Label,
                item.Caption,
                records.TryGetValue(item.RecordId, out var record) ? RecordProjection.Summary(record) : null))]);
    }

    private async Task<HashSet<Guid>> KnownRecordsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();

        return wanted.Count == 0
            ? []
            : [.. await context.Sessions.AsNoTracking().Where(record => wanted.Contains(record.Id)).Select(record => record.Id).ToListAsync(cancellationToken)];
    }

    /// <summary>Whether another set has the name. The column compares without case.</summary>
    private Task<bool> NameTakenAsync(string name, Guid? except, CancellationToken cancellationToken) =>
        context.ComparisonSets.AnyAsync(set => set.Name == name && set.Id != except, cancellationToken);

    /// <summary>
    /// Saves, and answers false where the unique name stopped it: a set of that name was saved
    /// between the check and the write, in another window.
    /// </summary>
    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);

            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }

    private void Announce(Guid id, string change) =>
        events.Publish(BridgeEventTypes.ComparisonsChanged, new ComparisonsChangedDto(id, change));

    private static List<ComparisonSetItem> Rows(IReadOnlyList<ComparisonSetItemRequest> items, Guid setId = default) =>
        [.. items.Select((item, position) => new ComparisonSetItem
        {
            Id = Guid.NewGuid(),
            SetId = setId,
            Position = position,
            RecordId = item.RecordId,
            Label = item.Label,
            Caption = item.Caption,
        })];

    /// <summary>The options as stored; the view's defaults where they cannot be read.</summary>
    private static ComparisonOptionsDto ReadOptions(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ComparisonOptionsDto>(json, Json) ?? new ComparisonOptionsDto();
        }
        catch (JsonException)
        {
            return new ComparisonOptionsDto();
        }
    }

    private static string Taken(string name) => $"A set named \"{name}\" exists. Choose another name.";

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
