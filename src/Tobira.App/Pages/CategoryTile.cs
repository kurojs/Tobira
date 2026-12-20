using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Tobira.Pages;

/// <summary>One coloured category card on the Search page.</summary>
public sealed class CategoryTile
{
    private static readonly uint[] Colors =
    {
        0x8E5A2B, 0x2F6F5E, 0x3E5C99, 0x8B3A62, 0x6B4C9A, 0xA6512B, 0x2E7189, 0x56702D,
    };

    // Apple genre ids mapped to Segoe glyphs; anything else gets the headphones.
    private static readonly Dictionary<int, string> Glyphs = new()
    {
        [1301] = "\uE790", [1303] = "\uE76E", [1304] = "\uE7BE", [1305] = "\uE716", [1309] = "\uE8B2",
        [1310] = "\uE8D6", [1314] = "\uEB52", [1318] = "\uE950", [1321] = "\uE821", [1324] = "\uE902",
        [1483] = "\uE82D", [1487] = "\uE81C", [1488] = "\uE721", [1489] = "\uE789", [1502] = "\uE7FC",
        [1512] = "\uE95E", [1533] = "\uE9CA", [1545] = "\uE7C1",
    };

    public required int Id { get; init; }

    public required string Name { get; init; }

    public required string Glyph { get; init; }

    public required Brush Brush { get; init; }

    public static CategoryTile For(int id, string name, int index)
    {
        var rgb = Colors[index % Colors.Length];
        return new CategoryTile
        {
            Id = id,
            Name = name,
            Glyph = Glyphs.GetValueOrDefault(id, "\uE7F6"),
            Brush = new SolidColorBrush(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)),
        };
    }
}