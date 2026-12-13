using System.Text;
using New_FontOverrideCss.Configuration;
using New_FontOverrideCss.UserCss;
using static New_FontOverrideCss.Tests.ConfigParserTests;

namespace New_FontOverrideCss.Tests;

public sealed class UserCssMetadataTests
{
    [Test]
    [Arguments("version: 01.0.1")]
    [Arguments("version: 1.0")]
    [Arguments("version: 1.0.0-rc")]
    [Arguments("name: 'bad */'")]
    [Arguments("description: '==UserStyle=='")]
    [Arguments("supportURL: file:///a")]
    [Arguments("updateURL: relative.css")]
    [Arguments("homepageURL: ftp://example.org")]
    [Arguments("preprocessor: less")]
    [Arguments("author: null")]
    public async Task InvalidMetadataRejectedInBothFormats(string field)
    {
        var bytes = Encoding.UTF8.GetBytes($"usercss: {{ {field} }}\n{Valid}");
        await Assert.That(() => ConfigParser.Parse(bytes)).Throws<InvalidDataException>();
        await Assert.That(() => ConfigParser.Parse(bytes, true)).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("alternatives: [sans]")]
    [Arguments("alternatives: [unknown]")]
    [Arguments("alternatives: alt")]
    [Arguments("alternatives: [alt, alt]")]
    [Arguments("alternatives: null")]
    [Arguments("label: '*/'")]
    public async Task InvalidGroup(string field)
    {
        string yaml = Valid.Replace("target:", field + ", target:") + "\n  alt: {normal: {400: Alt}}";
        await Assert.That(() => Parse(yaml)).Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("Disabled")]
    [Arguments("name*")]
    public async Task ImplicitLabelOnlyCheckedForUserCss(string id)
    {
        var bytes = Encoding.UTF8.GetBytes(Valid.Replace("sans", id));
        _ = ConfigParser.Parse(bytes);
        await Assert.That(() => ConfigParser.Parse(bytes, true)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task OptionalFieldsAndEscapedLabels()
    {
        var yaml = """
            usercss:
              version: 2.3.4
              name: Example
              namespace: test
              homepageURL: https://example.org/
              updateURL: http://localhost:8000/test.user.css
              description: 説明
              author: Author
              license: MIT
            groups:
              g: {label: 'A"B', target: a, alternatives: [], families: [Arial]}
            fonts:
              a: {label: 'C:\Font', normal: {400: Regular}}
            """;
        var result = UserCssGenerator.Generate(Parse(yaml));
        await Assert.That(result).Contains("@version        2.3.4\n@description    説明");
        await Assert.That(result).Contains("@updateURL      http://localhost:8000/test.user.css");
        await Assert.That(result).Contains("group_g \"A\\\"B\"");
        await Assert.That(result).Contains("\"font_a:C:\\\\Font*\"");
    }

    [Test]
    public async Task DuplicateChoiceLabelIsRejected()
    {
        var yaml = Valid.Replace("target:", "alternatives: [b], target:")
            .Replace("normal:", "label: Main\n    normal:") + "\n  b: {label: main, normal: {400: B}}";
        await Assert.That(() => Parse(yaml)).Throws<InvalidDataException>();
    }
}
