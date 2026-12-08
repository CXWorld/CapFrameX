namespace CapFrameX.Service.Data.Models;

/// <summary>
/// A comparison the user saved under a name: which records, in which order, and how the comparison
/// view showed them.
/// </summary>
/// <remarks>
/// A set holds references and the user's arrangement, never numbers or frames: what it shows is
/// worked out again from the records whenever it is opened, so a record whose capture was edited
/// reads as it now is. It names its records through <see cref="ComparisonSetItem"/> rather than by
/// owning them, as a <see cref="Suite"/> owns its sessions: one record may be in any number of sets,
/// and deleting a set deletes no record.
/// </remarks>
public class ComparisonSet
{
    /// <summary>The version of <see cref="OptionsJson"/>'s shape this set was written with.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Identity of the set.</summary>
    public Guid Id { get; set; }

    /// <summary>What the user called it; unique among the sets, ignoring case.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>An optional note about what it compares.</summary>
    public string? Description { get; set; }

    /// <summary>The shape <see cref="OptionsJson"/> was written in.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Counts every saved change, so a save made against an older one can be refused.</summary>
    public int Revision { get; set; } = 1;

    /// <summary>
    /// How the comparison view showed the set - metrics, labels, order, baseline, tab, range - as
    /// JSON. The view's to interpret; the service only checks what it can check.
    /// </summary>
    public string OptionsJson { get; set; } = "{}";

    /// <summary>When it was saved first, UTC.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When it was saved last, UTC.</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>Its records, in their order.</summary>
    public List<ComparisonSetItem> Items { get; set; } = [];
}
