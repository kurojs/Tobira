using System.Text.RegularExpressions;

namespace Tobira.Core.Catalog;

public static partial class ArtworkUrls
{
    [GeneratedRegex(@"/(\d+)x\d+(?:bb|cc)?(?:-\d+)?\.(jpg|png|webp)$")]
    private static partial Regex Size();

    /// <summary>Asks Apple's image server for at least 600 px; other hosts are left as they are.</summary>
    public static string HighRes(string url) =>
        url.Contains(".mzstatic.com/", StringComparison.OrdinalIgnoreCase)
            ? Size().Replace(url, m => int.Parse(m.Groups[1].Value) >= 600 ? m.Value : $"/600x600bb.{m.Groups[2].Value}")
            : url;
}
