using New_FontOverrideCss.Configuration;

namespace New_FontOverrideCss.Css;

/// <summary>両形式で同じCSS値を生成する。LESSの補間開始文字だけはCSSの文字参照にする。</summary>
internal static class CssSyntax
{
    public static string Weight(Face face) => face.Weight.Replace('-', ' ');

    public static string Sources(Face face, bool less = false) =>
        string.Join(", ", face.Sources.Select(name => $"local({Quote(name, less)})"));

    public static string Quote(string name, bool less = false)
    {
        string escaped = name.Replace("\\", "\\\\").Replace("\"", "\\\"");
        if (less)
        {
            escaped = escaped.Replace("@{", @"\40 {").Replace("${", @"\24 {");
        }
        return "\"" + escaped + "\"";
    }
}
