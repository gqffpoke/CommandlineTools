using System.Text;
using New_FontOverrideCss.Configuration;
using New_FontOverrideCss.Css;
using static New_FontOverrideCss.UserCss.UserCssIdentifier;

namespace New_FontOverrideCss.UserCss;

/// <summary>フォントごとにMixinを一度定義し、選択値に一致する定義だけをStylusで展開する。</summary>
internal static class UserCssGenerator
{
    private const string Common = """
        // Common mixin

        .face(@family; @weight; @style; @src) {
          @font-face {
            font-family: @family;
            src: @src;
            font-weight: @weight;
            font-style: @style;
          }
        }

        // Fonts
        """;

    public static string Generate(FontConfig config)
    {
        var output = new StringBuilder();
        UserCssMetadataWriter.Write(output, config);
        output.Append(Common.ReplaceLineEndings("\n")).Append('\n');
        var targets = config.Targets(true).ToHashSet();
        foreach (var (id, font) in config.Fonts)
        {
            if (targets.Contains(id))
            {
                WriteFont(output, id, font);
            }
        }
        output.Append("\n.apply(off; @family) {}\n\n// Groups\n");
        foreach (var group in config.Groups)
        {
            string list = FamiliesId(group.Name);
            output.Append("\n@").Append(list).Append(":\n  ")
                .AppendJoin(",\n  ", group.Families.Select(f => CssSyntax.Quote(f, less: true)))
                .Append(";\n\neach(@").Append(list).Append(", {\n  .apply(@")
                .Append(GroupId(group.Name)).Append("; @value);\n});\n");
        }

        // Stylusはセクションが空のスタイルを拒否する。
        output.Append("\n// Empty-style fallback\n\n& when ")
            .AppendJoin("\n  and ", config.Groups.Select(g => $"(@{GroupId(g.Name)} = off)"))
            .Append(" {\n  @media not all {\n    :root {\n      color: inherit;\n    }\n  }\n}\n");
        return output.ToString();
    }

    private static void WriteFont(StringBuilder output, string id, FontDefinition font)
    {
        output.Append("\n.apply(").Append(FontId(id)).Append("; @family) {\n");
        Style? previous = null;
        foreach (var face in font.Faces)
        {
            if (previous != null && previous != face.Style)
            {
                output.Append('\n');
            }
            output.Append("  .face(@family; ").Append(CssSyntax.Weight(face)).Append("; ")
                .Append(face.Descriptor).Append("; ").Append(CssSyntax.Sources(face, less: true))
                .Append(";);\n");
            previous = face.Style;
        }
        output.Append("}\n");
    }
}
