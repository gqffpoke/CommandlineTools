using New_FontOverrideCss.Fonts;
using static New_FontOverrideCss.Tests.ConfigParserTests;

namespace New_FontOverrideCss.Tests;

public sealed class DirectWriteFontCatalogTests
{
    [Test]
    public async Task RealPostScriptNameResolves()
    {
        var fonts = DirectWriteFontCatalog.Enumerate();
        await Assert.That(fonts.Count).IsGreaterThan(0);
        var name = fonts.SelectMany(f => f.PostScript).First().Value;
        FontInspector.Check(Parse(Valid.Replace("Regular", "'" + name.Replace("'", "''") + "'")), fonts);
    }
}
