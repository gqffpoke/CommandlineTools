namespace New_FontOverrideCss.Configuration;

/// <summary>グループとファミリーは入力順、フェイスはCSS出力順に保持する。</summary>
internal sealed record FontConfig(List<Group> Groups, Dictionary<string, List<Face>> Fonts)
{
    public IEnumerable<string> Targets => Groups.Select(g => g.Target).Distinct();
}

internal sealed record Group(string Name, string Target, List<string> Families);
internal enum Style { Normal, Italic, Oblique }

internal sealed record Face(Style Style, int Min, int Max, List<string> Sources)
{
    public string Descriptor => Style.ToString().ToLowerInvariant();
    public string Weight => Min == Max ? $"{Min}" : $"{Min}-{Max}";
}
