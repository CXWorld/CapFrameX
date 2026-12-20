using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// Lays the groups of CPU cores of a design out for a processor. A host registers one where the service was built with the
/// model of CapFrameX 1.x's designer.
/// </summary>
public interface IOverlayCoreLayout
{
    /// <summary>Gives each group that names cores by their role the cores there are, and the tiles around it their room.</summary>
    /// <param name="json">The design as a profile holds it.</param>
    /// <param name="sensors">The sensors of this PC.</param>
    /// <returns>The design to show; the text it was given where there is nothing to lay out.</returns>
    string LayOut(string json, IReadOnlyList<SensorDescriptor> sensors);
}

/// <summary>
/// Designs as this PC shows them.
/// </summary>
/// <remarks>
/// A design fits every processor: it says "the E-cores" (<c>role:cpu-loads|E</c>), and how many there are is known only where
/// it is shown. So a group is laid out whenever a design is shown - in the game, in a preview and in the editor - and no file
/// is changed for it. That is what 1.x does in <c>OverlayRuntimeSourceBinder</c>. Thread-safe.
/// </remarks>
/// <param name="sensors">Asks for the sensors of this machine. The first answer may take seconds.</param>
/// <param name="layout">Lays them out; <c>null</c> where this build cannot, which shows what the file has.</param>
public sealed class OverlayShownDesigns(Func<CancellationToken, Task<IReadOnlyList<SensorDescriptor>>> sensors, IOverlayCoreLayout? layout)
{
    /// <summary>A preview asks for the same design picture after picture. They may hold pictures of their own, so few are kept.</summary>
    private const int Kept = 4;

    private readonly Lock _gate = new();

    // The one asked for last comes first.
    private readonly List<(string File, IReadOnlyList<SensorDescriptor> Sensors, OverlayDesign Design)> _known = [];

    /// <summary>Whether a design may look another way on this PC than its file says.</summary>
    /// <param name="design">The design.</param>
    public bool DependsOnThisPc(OverlayDesign design)
    {
        ArgumentNullException.ThrowIfNull(design);

        return layout is not null && design.SourceJson is not null;
    }

    /// <summary>
    /// A design as this PC shows it. Only one with groups of cores waits for the sensors, and only the first time; the answer
    /// is there at once when they are known.
    /// </summary>
    /// <param name="design">The design as its file has it.</param>
    /// <param name="cancellationToken">Cancels the question for the sensors.</param>
    public async Task<OverlayDesign> ForThisPcAsync(OverlayDesign design, CancellationToken cancellationToken = default)
    {
        if (!DependsOnThisPc(design) || await sensors(cancellationToken) is not { Count: > 0 } found)
        {
            return design;
        }

        var file = design.SourceJson!;

        lock (_gate)
        {
            if (_known.FindIndex(known => ReferenceEquals(known.Sensors, found) && known.Design.Id == design.Id && known.File == file) is var at and >= 0)
            {
                var known = _known[at];

                _known.RemoveAt(at);
                _known.Insert(0, known);

                return known.Design;
            }
        }

        var text = layout!.LayOut(file, found);
        var shown = design;

        if (text != file)
        {
            try
            {
                shown = OverlayDesign.Parse(design.Id, text);
            }
            catch (OverlaySceneException)
            {
                // More cores than the renderer takes widgets: it shows what the file has.
            }
        }

        lock (_gate)
        {
            _known.Insert(0, (file, found, shown));
            _known.RemoveRange(Math.Min(_known.Count, Kept), Math.Max(0, _known.Count - Kept));
        }

        return shown;
    }
}
