using System.Globalization;
using System.Text;

namespace CapFrameX.Service.OverlayEditor;

/// <summary>
/// Keeps the pictures of a session's designs once. A design carries them as text, up to a megabyte, and fifty steps to
/// take back would hold fifty copies.
/// </summary>
internal sealed class PictureStore
{
    private const string Begin = "data:image/";

    // No design contains it: JSON writes a control character as an escape.
    private const char Mark = '\u0001';

    private readonly List<string> _pictures = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);

    /// <summary>The design with a mark for every picture.</summary>
    public string Pack(string json)
    {
        var packed = new StringBuilder();
        var from = 0;

        while (json.IndexOf(Begin, from, StringComparison.Ordinal) is var at and >= 0 && json.IndexOf('"', at) is var end and >= 0)
        {
            var picture = json[at..end];

            if (!_places.TryGetValue(picture, out var place))
            {
                _places[picture] = place = _pictures.Count;
                _pictures.Add(picture);
            }

            packed.Append(json, from, at - from).Append(Mark).Append(CultureInfo.InvariantCulture, $"{place}").Append(Mark);
            from = end;
        }

        return packed.Append(json, from, json.Length - from).ToString();
    }

    /// <summary>The design as it was.</summary>
    public string Unpack(string packed)
    {
        var parts = packed.Split(Mark);

        for (var index = 1; index < parts.Length; index += 2)
        {
            parts[index] = _pictures[int.Parse(parts[index], CultureInfo.InvariantCulture)];
        }

        return string.Concat(parts);
    }
}
