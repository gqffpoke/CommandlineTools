using System.Text;
using New_FontOverrideCss.Configuration;

namespace New_FontOverrideCss.Css;

/// <summary>検証済みの設定を環境に依存しないCSSに変換する。</summary>
internal static class CssGenerator
{
    public static string Generate(FontConfig config)
    {
        var css = new StringBuilder();
        foreach (var group in config.Groups)
        {
            foreach (var family in group.Families)
            {
                foreach (var face in config.Fonts[group.Target])
                {
                    if (css.Length > 0)
                    {
                        css.Append('\n');
                    }

                    css.Append("@font-face {\n  font-family: ").Append(Quote(family))
                        .Append(";\n  src: ").AppendJoin(", ", face.Sources.Select(name => $"local({Quote(name)})"))
                        .Append(";\n  font-weight: ").Append(face.Weight.Replace('-', ' '))
                        .Append(";\n  font-style: ").Append(face.Descriptor).Append(";\n}\n");
                }
            }
        }
        return css.ToString();
    }

    private static string Quote(string name) =>
        "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
