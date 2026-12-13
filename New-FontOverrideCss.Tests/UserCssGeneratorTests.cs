using New_FontOverrideCss.Configuration;
using New_FontOverrideCss.Css;
using New_FontOverrideCss.UserCss;
using static New_FontOverrideCss.Tests.ConfigParserTests;

namespace New_FontOverrideCss.Tests;

public sealed class UserCssGeneratorTests
{
    [Test]
    public async Task MinimalV1Configuration()
    {
        var config = Parse("groups: {g: {target: a, families: [Arial]}}\nfonts: {a: {normal: {400: Regular}}}");
        var expected = """
            /* ==UserStyle==
            @name           Font Override
            @namespace      New-FontOverrideCss
            @version        1.0.0
            @preprocessor   less

            @var select group_g "g" {
              "font_a:a*": "font_a",
              "off:Disabled": "off"
            }
            ==/UserStyle== */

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

            .apply(font_a; @family) {
              .face(@family; 400; normal; local("Regular"););
            }

            .apply(off; @family) {}

            // Groups

            @families_g:
              "Arial";

            each(@families_g, {
              .apply(@group_g; @value);
            });

            // Empty-style fallback

            & when (@group_g = off) {
              @media not all {
                :root {
                  color: inherit;
                }
              }
            }
            """.ReplaceLineEndings("\n") + "\n";
        await Assert.That(UserCssGenerator.Generate(config)).IsEqualTo(expected);
    }

    [Test]
    public async Task SharedDefinitionsAndInterpolation()
    {
        var config = Parse("""
            groups:
              a: {target: main, alternatives: [alt], families: ['A@{x}']}
              b: {target: alt, families: [B]}
            fonts:
              alt: {normal: {100-600: ['A${x}', 'B"C']}, oblique: {800: Heavy}}
              main: {normal: {400: Main}}
              unused: {normal: {400: Unused}}
            """);
        string result = UserCssGenerator.Generate(config);
        await Assert.That(result.Split(".apply(font_alt;").Length).IsEqualTo(2);
        await Assert.That(result.Contains("Unused")).IsFalse();
        await Assert.That(result).Contains(@"A\40 {x}");
        await Assert.That(result).Contains("100 600; normal; local(\"A\\24 {x}\"), local(\"B\\\"C\")");
        await Assert.That(result).Contains("\n\n  .face(@family; 800; oblique;");
        await Assert.That(CssGenerator.Generate(config)).Contains("A@{x}");
    }

    [Test]
    public async Task CheckedInExamplesMatchBothGenerators()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "Examples");
        var config = ConfigParser.Parse(File.ReadAllBytes(Path.Combine(directory, "config.example.yaml")), true);
        foreach (string suffix in new[] { ".css", ".user.css" })
        {
            string expected = File.ReadAllText(Path.Combine(directory, "output.example" + suffix));
            string actual = suffix == ".css" ? CssGenerator.Generate(config) : UserCssGenerator.Generate(config);
            await Assert.That(actual).IsEqualTo(expected.ReplaceLineEndings("\n"));
        }
    }
}
