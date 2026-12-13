using static New_FontOverrideCss.UserCss.UserCssIdentifier;

namespace New_FontOverrideCss.Tests;

public sealed class UserCssIdentifierTests
{
    [Test]
    [Arguments("example-font", "font_example_font")]
    [Arguments("example_font", "fontx_6578616D706C655F666F6E74")]
    [Arguments("日本語", "fontx_E697A5E69CACE8AA9E")]
    [Arguments("off", "font_off")]
    [Arguments("A-b", "font_A_b")]
    public async Task StableId(string name, string expected) =>
        await Assert.That(FontId(name)).IsEqualTo(expected);

    [Test]
    public async Task DistinctPrefixes()
    {
        await Assert.That(GroupId("a-b")).IsEqualTo("group_a_b");
        await Assert.That(FamiliesId("a-b")).IsEqualTo("families_a_b");
        await Assert.That(GroupId("a_b")).IsEqualTo("groupx_615F62");
    }
}
