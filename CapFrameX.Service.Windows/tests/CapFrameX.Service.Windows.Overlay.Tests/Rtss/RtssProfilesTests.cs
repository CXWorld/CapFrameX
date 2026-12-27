using CapFrameX.Service.Windows.Overlay.Rtss;

namespace CapFrameX.Service.Windows.Overlay.Tests.Rtss;

/// <summary>What the user has set in RTSS, in files as RTSS writes them.</summary>
public sealed class RtssProfilesTests : IDisposable
{
    private const string Global = "[OSD]\r\nEnableOSD=1\r\nEnableBgnd=1\r\nEnableFill=1\r\nBaseColor=00FF8000\r\nBgndColor=00000000\r\nFillColor=80102030\r\n[Statistics]\r\nPeakFramerateCalc=0\r\n";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("CfxRtss_");
    private readonly RtssProfiles _profiles;
    private readonly List<int> _asked = [];
    private DateTime _written = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
    private string? _game = "game.exe";

    public RtssProfilesTests() => _profiles = new RtssProfiles(() => _folder.FullName, process =>
    {
        _asked.Add(process);

        return _game;
    });

    public void Dispose() => _folder.Delete(recursive: true);

    private string Write(string name, string text)
    {
        var file = Path.Combine(_folder.CreateSubdirectory("Profiles").FullName, name);

        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, _written = _written.AddSeconds(1));

        return file;
    }

    [Fact]
    public void The_colour_is_that_of_the_display()
    {
        Write("Global", Global);

        Assert.Equal("80102030", _profiles.Display(1).Background);
    }

    [Theory]
    [InlineData("EnableFill=1", "EnableFill=0")]
    [InlineData("EnableFill=1", "")]
    [InlineData("FillColor=80102030", "")]
    [InlineData("FillColor=80102030", "FillColor=00102030")] // not to be seen
    [InlineData("FillColor=80102030", "FillColor=80102030><S=900>")]
    [InlineData("FillColor=80102030", "FillColor=-1")]
    [InlineData("[OSD]", "[Other]")]
    public void Without_one_there_is_none(string line, string instead)
    {
        Write("Global", Global.Replace(line, instead));

        Assert.Null(_profiles.Display(1).Background);
    }

    [Theory]
    [InlineData("[OSD]\nEnableFill\t\t= 0\n", null)]
    [InlineData("[OSD]\nFillColor\t\t= ff000000\n", "FF000000")]
    [InlineData("[Hooking]\nEnableHooking\t\t= 1", "80102030")]
    public void A_game_has_what_differs(string own, string? background)
    {
        Write("Global", Global);
        Write("game.exe.cfg", own);
        Write("other.exe.cfg", "[OSD]\nFillColor=11111111\n");

        Assert.Equal(background, _profiles.Display(1).Background);
    }

    [Theory]
    [InlineData("1", null, 0)]
    [InlineData("0", null, 1)]
    [InlineData("0", "0", 1)]
    [InlineData("1", "0", 2)]
    [InlineData("0", "1", 0)]
    [InlineData("?", null, 0)]
    public void The_display_is_switched_off_for_all_games_or_for_one(string all, string? own, int expected)
    {
        Write("Global", Global.Replace("EnableOSD=1", "EnableOSD=" + all));

        if (own is not null)
        {
            Write("game.exe.cfg", "[OSD]\nEnableOSD = " + own);
        }

        Assert.Equal((RtssSwitch)expected, _profiles.Display(1).Switch);
    }

    [Fact]
    public void A_change_is_there_at_once()
    {
        Write("Global", Global);
        _profiles.Display(1);

        Write("Global", Global.Replace("80102030", "40102030"));
        Assert.Equal("40102030", _profiles.Display(1).Background);

        var own = Write("game.exe.cfg", "[OSD]\nEnableFill=0");
        Assert.Null(_profiles.Display(1).Background);

        File.Delete(own);
        Assert.Equal("40102030", _profiles.Display(1).Background);
    }

    [Fact]
    public void While_rtss_writes_it_what_was_there_before_holds()
    {
        var file = Write("Global", Global);
        _profiles.Display(1);

        Write("Global", Global.Replace("80102030", "40102030"));

        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal("80102030", _profiles.Display(1).Background);
        }

        Assert.Equal("40102030", _profiles.Display(1).Background);
    }

    [Fact]
    public void The_name_of_a_game_is_asked_for_once_and_again_where_there_was_none()
    {
        Write("Global", Global);
        Write("game.exe.cfg", "[OSD]\nFillColor=40102030");
        _game = null;

        Assert.Equal("80102030", _profiles.Display(1).Background);

        _game = "game.exe";
        Assert.Equal("40102030", _profiles.Display(1).Background);
        Assert.Equal("40102030", _profiles.Display(1).Background);
        Assert.Equal([1, 1], _asked);

        _profiles.Display(2);
        Assert.Equal([1, 1, 2], _asked);
    }

    [Fact]
    public void Where_there_is_no_rtss_or_no_file_there_is_no_background()
    {
        Assert.Null(_profiles.Display(1).Background);
        Assert.Equal(default, new RtssProfiles(() => null, _ => null).Display(1));
    }

    [Fact]
    public void A_file_that_is_no_profile_is_not_read()
    {
        Write("Global", Global + new string(' ', 300_000));

        Assert.Null(_profiles.Display(1).Background);
    }
}
