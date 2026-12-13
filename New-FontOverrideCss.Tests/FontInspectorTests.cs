using New_FontOverrideCss.Configuration;
using New_FontOverrideCss.Fonts;
using static New_FontOverrideCss.Tests.ConfigParserTests;

namespace New_FontOverrideCss.Tests;

public sealed class FontInspectorTests
{
    private static readonly InstalledFont Font = new([new("ja", "日本語")], [],
        [new("ja", "日本語 標準"), new("en-US", "Eng Regular")], [new("en", "Eng-PS")], 700, Style.Italic);

    [Test]
    public async Task OnlyUserCssChecksAdditionalChoices()
    {
        var config = Parse(Valid.Replace("target:", "alternatives: [alt], target:").Replace("Regular", "Eng-PS")
            + "\n  alt: {normal: {400: Missing}}\n  unused: {normal: {400: Unused}}");
        FontInspector.Check(config, [Font]);
        var ex = await Assert.That(() => FontInspector.Check(config, [Font], true)).Throws<InvalidDataException>();
        await Assert.That(ex!.Message).Contains("Missing");
        await Assert.That(ex.Message.Contains("Unused")).IsFalse();
    }

    [Test]
    public async Task SearchAndCheckUseDifferentNames()
    {
        await Assert.That(FontInspector.Search([Font], "日本").Count()).IsEqualTo(1);
        await Assert.That(FontInspector.Search([Font], "eng-ps").Count()).IsEqualTo(1);
        FontInspector.Check(Parse(Valid.Replace("Regular", "[missing, ENG-PS]")), [Font]);
        FontInspector.Check(Parse(Valid.Replace("Regular", "Eng Regular")), [Font]);
        await Assert.That(() => FontInspector.Check(Parse(Valid.Replace("Regular", "日本語 標準")), [Font]))
            .Throws<InvalidDataException>();
    }
}
