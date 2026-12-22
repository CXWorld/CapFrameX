using System.Text.Json.Nodes;
using CapFrameX.Contracts.Configuration;
using CapFrameX.Service.Core.Platform;

namespace CapFrameX.Service.Application.Overlay;

/// <summary>
/// What a design asks for to spare an OLED screen: the overlay moves by a pixel now and then, on the way 1.x moves it
/// (<see cref="OsdPixelOrbit"/>). The renderers know nothing of it: it is added to the margins, so it takes every way to the screen.
/// </summary>
/// <param name="IntervalSeconds">How many seconds lie between two moves.</param>
/// <param name="Radius">How many pixels it moves away at most.</param>
public readonly record struct OverlayPixelShift(int IntervalSeconds, int Radius)
{
    /// <summary>Reads a design's <c>pixelShift</c>. What is out of range is brought into it, as in 1.x: only the editor refuses it.</summary>
    internal static OverlayPixelShift? Read(JsonNode? node) => node is not JsonObject shift ? null : new OverlayPixelShift(
        OsdPixelOrbit.ClampInterval(Whole(shift["intervalSeconds"]) ?? OsdPixelOrbit.DefaultIntervalSeconds),
        OsdPixelOrbit.ClampRadius(Whole(shift["radius"]) ?? OsdPixelOrbit.DefaultRadius));

    /// <summary>The place at a moment: never nearer to the edge than the margins of the user.</summary>
    /// <param name="options">Size and place as the user has them.</param>
    /// <param name="milliseconds">The moment, on a clock that never goes back.</param>
    internal OverlayOptions Move(OverlayOptions options, long milliseconds)
    {
        var (x, y) = OsdPixelOrbit.GetOffset(IntervalSeconds, Radius, milliseconds);

        return options with { MarginX = options.MarginX + x, MarginY = options.MarginY + y };
    }

    private static int? Whole(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<long>(out var number) ? (int)Math.Clamp(number, int.MinValue, int.MaxValue) : null;
}
