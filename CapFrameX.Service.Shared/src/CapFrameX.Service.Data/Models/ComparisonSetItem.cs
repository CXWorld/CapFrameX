namespace CapFrameX.Service.Data.Models;

/// <summary>
/// One record of a <see cref="ComparisonSet"/>, at its place in the set's order.
/// </summary>
/// <remarks>
/// <see cref="RecordId"/> is not a foreign key on purpose. A record deleted from the library - its
/// capture moved to the trash - would otherwise take its place in every set with it, silently; as
/// a plain reference it stays, the set still opens, and the service reports it as missing so the
/// user decides what becomes of it. <see cref="Caption"/> is what lets the view say which capture
/// that was.
/// </remarks>
public class ComparisonSetItem
{
    /// <summary>Identity of the item.</summary>
    public Guid Id { get; set; }

    /// <summary>The set it belongs to.</summary>
    public Guid SetId { get; set; }

    /// <summary>The set it belongs to.</summary>
    public ComparisonSet Set { get; set; } = null!;

    /// <summary>Its place in the set, from zero: the order the records were chosen in.</summary>
    public int Position { get; set; }

    /// <summary>The record, by its identity in the library.</summary>
    public Guid RecordId { get; set; }

    /// <summary>What the user named the record in this set, if anything.</summary>
    public string? Label { get; set; }

    /// <summary>What the record was called when the set was saved, to name it once it is gone.</summary>
    public string? Caption { get; set; }
}
