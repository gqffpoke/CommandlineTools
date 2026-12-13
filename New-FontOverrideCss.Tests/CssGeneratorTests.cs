using New_FontOverrideCss.Css;
using static New_FontOverrideCss.Tests.ConfigParserTests;

namespace New_FontOverrideCss.Tests;

public sealed class CssGeneratorTests
{
    [Test]
    public async Task SharedTargetPreservesGroupAndFamilyOrder()
    {
        var config = Parse("""
            groups:
              z: {target: shared, families: [Z, system-ui]}
              a: {target: shared, families: [A]}
            fonts:
              shared:
                oblique: {400: Z}
                normal: {1-1000: Z}
            """);
        string[] rules = CssGenerator.Generate(config).Split("\n\n");
        await Assert.That(rules.Length).IsEqualTo(6);
        await Assert.That(rules[0]).Contains("font-family: \"Z\";");
        await Assert.That(rules[0]).Contains("font-weight: 1 1000;");
        await Assert.That(rules[1]).Contains("font-style: oblique;");
        await Assert.That(rules[2]).Contains("font-family: \"system-ui\";");
        await Assert.That(rules[4]).Contains("font-family: \"A\";");
    }

    [Test]
    public async Task ExactCss()
    {
        var config = Parse("""
            groups:
              ja: {target: A, families: ['字"体']}
            fonts:
              A:
                italic: {400: Italic}
                normal:
                  700: Bold
                  1-400: ['A\B', 'A Regular']
            """);
        var expected = """
            @font-face {
              font-family: "字\"体";
              src: local("A\\B"), local("A Regular");
              font-weight: 1 400;
              font-style: normal;
            }

            @font-face {
              font-family: "字\"体";
              src: local("Bold");
              font-weight: 700;
              font-style: normal;
            }

            @font-face {
              font-family: "字\"体";
              src: local("Italic");
              font-weight: 400;
              font-style: italic;
            }
            """.ReplaceLineEndings("\n") + "\n";
        await Assert.That(CssGenerator.Generate(config)).IsEqualTo(expected);
        await Assert.That(CssGenerator.Generate(config)).IsEqualTo(expected);
    }
}
