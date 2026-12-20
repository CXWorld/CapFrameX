namespace CapFrameX.Contracts.Localization
{
    /// <summary>Stands for 1.x's catalogues of texts, which only its messages need.</summary>
    internal static class CxLang
    {
        public static string Format(string key, params object[] arguments) => $"{key} {string.Join(", ", arguments)}";
    }
}

namespace CapFrameX.OSD.Integration
{
    /// <summary>What a design asks for its place on the screen, which is not compared.</summary>
    public readonly record struct OverlayPixelShift(int IntervalSeconds, int Radius);

    /// <summary>The room for a design in 1.x's shared memory.</summary>
    internal static class HookDesignChannel
    {
        public const int PayloadCapacity = 1024 * 1024;
    }
}
