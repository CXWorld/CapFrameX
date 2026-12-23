namespace CapFrameX.Service.Windows.Overlay.Tests;

/// <summary>How long the tests that open windows wait for the overlay.</summary>
public sealed class PatienceTests
{
    [Theory]
    [InlineData(9.75, 0, true)]
    [InlineData(10, 0, false)] // the program shows pictures, so the overlay is late
    [InlineData(9.75, 29.75, true)] // it stood still, which the overlay cannot help
    [InlineData(0, 30, false)]
    public void An_overlay_that_is_late_is_told_from_a_program_that_stands_still(double shown, double still, bool waits)
    {
        var patience = new Patience();

        for (var passed = 0.0; passed < shown; passed += 0.25)
        {
            patience.Pass(0.25, standsStill: false);
        }

        for (var passed = 0.0; passed < still; passed += 0.25)
        {
            patience.Pass(0.25, standsStill: true);
        }

        Assert.Equal(waits, patience.IsLeft);
    }

    [Fact]
    public void A_wait_in_vain_says_how_long_the_program_stood_still()
    {
        var patience = new Patience();
        patience.Pass(9.5, standsStill: false);
        patience.Pass(7, standsStill: true);

        Assert.Equal("9.5 s of pictures and 7 s in which the program stood still", patience.ToString());
    }
}
