namespace CapFrameX.Service.Windows.Platform.Tests;

/// <summary>The fonts DirectWrite finds, on the machine the tests run on.</summary>
public sealed class DirectWriteFontsTests
{
    [Fact]
    public void Families_are_named_as_the_renderer_finds_them()
    {
        var names = new DirectWriteFonts().GetNames();

        // Every Windows has these.
        Assert.Contains("Segoe UI", names);
        Assert.Contains("Consolas", names);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));

        // A weight is none of them: a design with that name would be drawn in another font.
        Assert.DoesNotContain("Segoe UI Semibold", names);
    }
}
