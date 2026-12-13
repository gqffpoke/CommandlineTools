using System.Text;
using New_FontOverrideCss.Configuration;

namespace New_FontOverrideCss.Tests;

public sealed class ConfigParserTests
{
    internal const string Valid = """
        groups:
          本文: { target: sans, families: [Arial, メイリオ] }
        fonts:
          sans:
            normal:
              400: Regular
        """;

    internal static FontConfig Parse(string yaml) => ConfigParser.Parse(Encoding.UTF8.GetBytes(yaml));

    [Test]
    public async Task AcceptsBomCommentsAndUnusedFonts()
    {
        var config = Parse("\uFEFF# test\n" + Valid + "\n  unused: {normal: {'1-1000': [Foo, Bar]}}");
        await Assert.That(config.Fonts.Count).IsEqualTo(2);
        await Assert.That(config.Groups.Single().Families[1]).IsEqualTo("メイリオ");
    }

    [Test]
    [Arguments("target: sans", "target: sans, target: sans")]
    [Arguments("target: sans", "taget: sans")]
    [Arguments("target: sans", "target: SANS")]
    [Arguments("families: [Arial, メイリオ]", "families: []")]
    [Arguments("Arial", "' Arial'")]
    [Arguments("Arial", "\"a\\tb\"")]
    [Arguments("normal:", "italic:")]
    [Arguments("400: Regular", "400: []")]
    [Arguments("Regular", "&name Regular")]
    [Arguments("groups:", "groups: &items")]
    [Arguments("Regular", "*unknown")]
    [Arguments("Regular", "'Bad '")]
    [Arguments("Arial", "''")]
    [Arguments("Arial", "メイリオ")]
    [Arguments("400: Regular", "400: Regular\n      401: []")]
    [Arguments("Regular", "!!str Regular")]
    [Arguments("Regular", "null")]
    [Arguments("Regular", "Regular\n---\n{}")]
    [Arguments("Regular", "Regular\n      '400': Another")]
    public async Task RejectsInvalidConfiguration(string before, string after)
    {
        await Assert.That(() => Parse(Valid.Replace(before, after))).Throws<InvalidDataException>();
    }

    [Test]
    public async Task RejectsMalformedUtf8()
    {
        await Assert.That(() => ConfigParser.Parse([0xff])).Throws<DecoderFallbackException>();
    }
}
