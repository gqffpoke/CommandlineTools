using System.Text;
using New_FontOverrideCss.Configuration;
using New_FontOverrideCss.Css;
using static New_FontOverrideCss.UserCss.UserCssIdentifier;

namespace New_FontOverrideCss.UserCss;

internal static class UserCssMetadataWriter
{
    public static void Write(StringBuilder output, FontConfig config)
    {
        var meta = config.UserCss;
        output.Append("/* ==UserStyle==\n");
        Field("name", meta.Name);
        Field("namespace", meta.Namespace);
        Field("version", meta.Version);
        Field("description", meta.Description);
        Field("author", meta.Author);
        Field("homepageURL", meta.HomepageUrl);
        Field("supportURL", meta.SupportUrl);
        Field("updateURL", meta.UpdateUrl);
        Field("license", meta.License);
        Field("preprocessor", "less");

        foreach (var group in config.Groups)
        {
            output.Append("\n@var select ").Append(GroupId(group.Name)).Append(' ')
                .Append(CssSyntax.Quote(group.DisplayName)).Append(" {\n");
            foreach (string id in group.Choices)
            {
                string key = FontId(id);
                string label = config.Fonts[id].Label ?? id;
                string mark = id == group.Target ? "*" : "";
                output.Append("  ").Append(CssSyntax.Quote($"{key}:{label}{mark}"))
                    .Append(": \"").Append(key).Append("\",\n");
            }
            output.Append("  \"off:Disabled\": \"off\"\n}\n");
        }
        output.Append("==/UserStyle== */\n\n");

        void Field(string key, string? value)
        {
            if (value != null)
            {
                output.Append('@').Append(key.PadRight(15)).Append(value).Append('\n');
            }
        }
    }
}
