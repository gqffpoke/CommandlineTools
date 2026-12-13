using New_FontOverrideCss.Configuration;
using static New_FontOverrideCss.Fonts.InstalledFont;

namespace New_FontOverrideCss.Fonts;

/// <summary>表示用の検索と、CSSで利用する名前の照合を分ける。</summary>
internal static class FontInspector
{
    public static IEnumerable<InstalledFont> Search(IEnumerable<InstalledFont> fonts, string? query) =>
        fonts.Where(f => string.IsNullOrEmpty(query) ||
                f.SearchNames.Any(n => n.Value.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => Preferred(f.Families), StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Style).ThenBy(f => f.Weight)
            .ThenBy(f => Preferred(f.PostScript), StringComparer.Ordinal)
            .ThenBy(f => Preferred(f.FullNames), StringComparer.Ordinal);

    public static void Check(FontConfig config, IEnumerable<InstalledFont> fonts, bool usercss = false)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var font in fonts)
        {
            if (Preferred(font.FullNames) is string full)
            {
                names.Add(full);
            }
            names.UnionWith(font.PostScript.Select(n => n.Value));
        }

        List<string> errors = [];
        foreach (string target in config.Targets(usercss))
        {
            foreach (var face in config.Fonts[target].Faces)
            {
                if (!face.Sources.Any(names.Contains))
                {
                    errors.Add($"fonts.{target}.{face.Descriptor}.{face.Weight}: フォントが見つかりません。候補 {string.Join(", ", face.Sources)}");
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
    }

    public static void Print(InstalledFont font)
    {
        const string missing = "取得不可";
        string? family = Preferred(font.Families);
        var others = font.Families.Where(n => n.Value != family)
            .OrderByDescending(n => n.Locale.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
            .Select(n => n.Value).Distinct();
        Console.WriteLine($"Family: {family ?? missing}");
        Console.WriteLine($"  Localized family: {string.Join(", ", others.DefaultIfEmpty(missing))}");
        Console.WriteLine($"  Face: {Preferred(font.Faces) ?? missing}");
        Console.WriteLine($"  Full name: {Preferred(font.FullNames) ?? missing}");
        Console.WriteLine($"  PostScript name: {Preferred(font.PostScript) ?? missing}");
        Console.WriteLine($"  Weight: {font.Weight}");
        Console.WriteLine($"  Style: {font.Style}");
        Console.WriteLine();
    }
}
