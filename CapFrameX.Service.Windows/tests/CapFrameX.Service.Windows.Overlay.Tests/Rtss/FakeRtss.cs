using System.IO.MemoryMappedFiles;
using System.Text;
using CapFrameX.Service.Windows.Overlay.Rtss;

namespace CapFrameX.Service.Windows.Overlay.Tests.Rtss;

/// <summary>
/// A memory as RTSS makes it, under a name of its own: that of the real one is never made or opened by a test. Laid out as RTSS 7.3.7 does, and as a
/// test wants it otherwise.
/// </summary>
internal sealed class FakeRtss : IDisposable
{
    public const int GameSize = 12416;
    public const int PlacesAt = 96;

    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly int _placeSize;
    private readonly int _places;

    public FakeRtss(int places = 8, int games = 16, uint version = 0x00020015, int placeSize = RtssMemory.PlaceBytes, long? length = null)
    {
        (_places, _placeSize) = (places, placeSize);
        GamesAt = PlacesAt + ((long)places * placeSize);

        Name = $"CfxTestRtss{Guid.NewGuid():N}";
        _file = MemoryMappedFile.CreateNew(Name, length ?? (GamesAt + ((long)games * GameSize)));
        _view = _file.CreateViewAccessor();
        Write(4, version);
        Write(8, GameSize);
        Write(12, (uint)GamesAt);
        Write(16, (uint)games);
        Write(20, (uint)placeSize);
        Write(24, PlacesAt);
        Write(28, (uint)places);
        Sign();
    }

    public string Name { get; }

    public long GamesAt { get; }

    /// <summary>How often RTSS was told to look.</summary>
    public int Redraws => _view.ReadInt32(32);

    public int Busy
    {
        get => _view.ReadInt32(36);
        set => _view.Write(36, value);
    }

    public RtssMemory Open(int processId = 1000) => new(Name, processId);

    public void Sign(uint signature = RtssMemory.Signature) => Write(0, signature);

    public void Write(long offset, uint value) => _view.Write(offset, value);

    public string Owner(int place) => Text(Place(place) + 256, 256);

    public string TextOf(int place) => Text(Place(place) + RtssMemory.TextAt, RtssMemory.TextBytes);

    public byte[] ObjectsOf(int place, int count) => Bytes(Place(place) + RtssMemory.ObjectsAt, count);

    public byte[] Everything(int place) => Bytes(Place(place), _placeSize);

    /// <summary>A place another program has.</summary>
    public void Take(int place, string owner, string text = "")
    {
        Put(Place(place) + 256, owner);
        Put(Place(place) + (_placeSize >= RtssMemory.PlaceBytes ? RtssMemory.TextAt : 0), text);
    }

    public void TakeAll()
    {
        for (var place = 1; place < _places; place++)
        {
            Take(place, $"program {place}");
        }
    }

    public void AddGame(int index, int processId, int width = 0, int height = 0)
    {
        var game = GamesAt + ((long)index * GameSize);

        _view.Write(game, processId);
        _view.Write(game + 9224, width);
        _view.Write(game + 9228, height);
    }

    public void Dispose()
    {
        _view.Dispose();
        _file.Dispose();
    }

    private long Place(int place) => PlacesAt + ((long)place * _placeSize);

    private void Put(long offset, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text + '\0');
        _view.WriteArray(offset, bytes, 0, bytes.Length);
    }

    private byte[] Bytes(long offset, int count)
    {
        var bytes = new byte[count];
        _view.ReadArray(offset, bytes, 0, count);

        return bytes;
    }

    private string Text(long offset, int most)
    {
        var bytes = Bytes(offset, most);

        return Encoding.Latin1.GetString(bytes, 0, Math.Max(0, Array.IndexOf(bytes, (byte)0)));
    }
}
