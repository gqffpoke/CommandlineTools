using New_FontOverrideCss.Configuration;

namespace New_FontOverrideCss.Fonts;

internal sealed record LocalName(string Locale, string Value);

/// <summary>DirectWriteの列挙順を保ち、英語名がなければ先頭の名前を使う。</summary>
internal sealed record InstalledFont(LocalName[] Families, LocalName[] Faces, LocalName[] FullNames,
    LocalName[] PostScript, int Weight, Style Style)
{
    public static string? Preferred(LocalName[] names) =>
        (names.FirstOrDefault(n => n.Locale.Equals("en-us", StringComparison.OrdinalIgnoreCase))
            ?? names.FirstOrDefault())?.Value;

    public IEnumerable<LocalName> SearchNames => Families.Concat(FullNames).Concat(PostScript);
}
