using System.Globalization;
using System.Text;

namespace CapFrameX.Service.Data.Tests;

/// <summary>
/// The measurements of a capture, packed and unpacked. Nothing here knows an operating system: run on Linux, it says that the runtime there
/// has Zstandard too and reads what Windows has packed.
/// </summary>
public sealed class PackedTextTests
{
    private static readonly string Frames =
        "{\"MsBetweenPresents\":[" + string.Join(",", Enumerable.Range(0, 40).Select(index => (16 + index % 5 * 0.25).ToString(CultureInfo.InvariantCulture))) + "],\"Name\":\"Sp\u00e4\u00dfe \u5e27 \U0001F600\"}";

    [Fact]
    public void What_was_packed_on_another_PC_is_read()
    {
        // Packed on Windows, 2026-12-25.
        var packed = Convert.FromBase64String("KLUv/STpfQIARAR7Ik1zQmV0d2VlblByZXNlbnRzIjpbMTYsMTYuMjUsMTYuNzUsMTcsXSwiTmFtZSI6IlNww6TDn2Ug5binIPCfmIAifQIAHZ1UhLY8AYRjvBI=");

        Assert.Equal(Frames, PackedText.Unpack(packed));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[NaN,1.0,-0.0,1E-07]")]
    [InlineData("{ \"spaces\" :\t[ 1 ,\r\n 2 ] }")]
    [InlineData("{\"zero\":\"\\u0000\"}")]
    public void Text_comes_back_letter_by_letter(string text) => Assert.Equal(text, PackedText.Unpack(PackedText.Pack(text)));

    [Fact]
    public void A_long_one_comes_back_too_and_takes_little_room()
    {
        var dice = new Random(1);
        var text = "[" + string.Join(",", Enumerable.Range(0, 400_000).Select(_ => Math.Round(6 + dice.NextDouble(), 4).ToString(CultureInfo.InvariantCulture))) + "]";

        var packed = PackedText.Pack(text)!;

        Assert.True(packed.Length < text.Length / 2, $"{packed.Length} of {text.Length}");
        Assert.Equal(text, PackedText.Unpack(packed));
    }

    [Fact]
    public void Nothing_stays_nothing()
    {
        Assert.Null(PackedText.Pack(null));
        Assert.Null(PackedText.Pack(string.Empty));
        Assert.Null(PackedText.Unpack(null));
        Assert.Null(PackedText.Unpack([]));
    }

    [Fact]
    public void Text_from_before_the_packing_is_read_as_it_is()
    {
        Assert.Equal(Frames, PackedText.Unpack(Encoding.UTF8.GetBytes(Frames)));
        Assert.Equal("[1.5,2.0]", PackedText.Unpack("[1.5,2.0]"u8.ToArray()));
    }

    [Fact]
    public void No_damage_gives_other_numbers()
    {
        var packed = PackedText.Pack(Frames)!;
        var unharmed = 0;

        for (var bit = 0; bit < packed.Length * 8; bit++)
        {
            var harmed = (byte[])packed.Clone();
            harmed[bit / 8] ^= (byte)(1 << (bit % 8));

            try
            {
                // There is one bit in the head that means nothing.
                Assert.Equal(Frames, PackedText.Unpack(harmed));
                unharmed++;
            }
            catch (InvalidDataException)
            {
                // As it should be.
            }
        }

        Assert.InRange(unharmed, 0, 1);

        for (var length = 1; length < packed.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => PackedText.Unpack(packed[..length]));
        }

        Assert.Throws<InvalidDataException>(() => PackedText.Unpack([.. packed, 0]));
        Assert.Throws<InvalidDataException>(() => PackedText.Unpack([.. packed, .. packed]));
        Assert.Throws<InvalidDataException>(() => PackedText.Unpack(new byte[100]));
    }
}
