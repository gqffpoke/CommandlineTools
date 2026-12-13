using New_FontOverrideCss.Configuration;
using static New_FontOverrideCss.Tests.ConfigParserTests;

namespace New_FontOverrideCss.Tests;

public sealed class ConfigValidatorTests
{
    [Test]
    [Arguments("0")]
    [Arguments("1001")]
    [Arguments("400-400")]
    [Arguments("500-400")]
    [Arguments("0400")]
    [Arguments("+400")]
    [Arguments("400.5")]
    [Arguments("４００")]
    [Arguments("100 - 300")]
    [Arguments("100–300")]
    [Arguments("normal")]
    [Arguments("1-2-3")]
    public async Task InvalidWeight(string value) =>
        await Assert.That(ConfigValidator.TryWeight(value, out _, out _)).IsFalse();

    [Test]
    public async Task ReportsIndependentErrorsTogether()
    {
        var yaml = Valid.Replace("メイリオ", "arial").Replace("Regular", "[Reg, reg]\n      100-400: Light");
        var error = await Assert.That(() => Parse(yaml)).Throws<InvalidDataException>();
        await Assert.That(error!.Message).Contains("groups.本文.families[1]");
        await Assert.That(error.Message).Contains("fonts.sans.normal.400[1]");
        await Assert.That(error.Message).Contains("100-400");
    }
}
