namespace New_FontOverrideCss.Configuration;

/// <summary>グループとファミリーは入力順、フェイスはCSS出力順に保持する。</summary>
internal sealed record FontConfig(List<Group> Groups, Dictionary<string, FontDefinition> Fonts)
{
    public UserCssMetadata UserCss { get; set; } = new();

    public IEnumerable<string> Targets(bool usercss) =>
        (usercss ? Groups.SelectMany(g => g.Choices) : Groups.Select(g => g.Target)).Distinct();
}

internal sealed record Group(string Name, string Target, List<string> Families, string? Label, List<string> Alternatives)
{
    public IEnumerable<string> Choices => Alternatives.Prepend(Target);
    public string DisplayName => Label ?? Name;
}

internal sealed record FontDefinition(string? Label, List<Face> Faces);

internal sealed record UserCssMetadata(
    string Name = "Font Override",
    string Namespace = "New-FontOverrideCss",
    string Version = "1.0.0",
    string? Description = null,
    string? Author = null,
    string? HomepageUrl = null,
    string? SupportUrl = null,
    string? UpdateUrl = null,
    string? License = null);

internal enum Style { Normal, Italic, Oblique }

internal sealed record Face(Style Style, int Min, int Max, List<string> Sources)
{
    public string Descriptor => Style.ToString().ToLowerInvariant();
    public string Weight => Min == Max ? $"{Min}" : $"{Min}-{Max}";
}
