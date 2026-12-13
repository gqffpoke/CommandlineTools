using System.Text;
using New_FontOverrideCss.Css;
using static New_FontOverrideCss.Tests.ConfigParserTests;

namespace New_FontOverrideCss.Tests;

public sealed class CliTests
{
    [Test]
    public async Task FormatIsExplicitAndIndependentOfExtension()
    {
        using var box = new Sandbox();
        File.WriteAllText(box.FilePath("config.yaml"), "usercss: {}\n" + Valid);
        var normal = await box.Run("-o", "test.user.css");
        await Assert.That(normal.Code).IsEqualTo(0);
        await Assert.That(File.ReadAllText(box.FilePath("test.user.css"))).IsEqualTo(CssGenerator.Generate(Parse(Valid)));
        var user = await box.Run("--usercss");
        await Assert.That(user.Code).IsEqualTo(0);
        await Assert.That(user.Output).StartsWith("/* ==UserStyle==\n");
        await Assert.That(user.Output.Contains('\r')).IsFalse();
        var file = await box.Run("--usercss", "-o", "test.css");
        await Assert.That(file.Code).IsEqualTo(0);
        await Assert.That(File.ReadAllBytes(box.FilePath("test.css")).SequenceEqual(Encoding.UTF8.GetBytes(user.Output))).IsTrue();
    }

    [Test]
    public async Task DoesNotCreateMissingParent()
    {
        using var box = new Sandbox();
        File.WriteAllText(box.FilePath("config.yaml"), Valid);
        var result = await box.Run("-o", "missing/out.css");
        await Assert.That(result.Code).IsEqualTo(1);
        await Assert.That(Directory.Exists(box.FilePath("missing"))).IsFalse();
    }

    [Test]
    public async Task DefaultAndExplicitPaths()
    {
        using var box = new Sandbox();
        File.WriteAllText(box.FilePath("config.yaml"), Valid);
        var result = await box.Run();
        await Assert.That(result.Code).IsEqualTo(0);
        await Assert.That(result.Error).IsEmpty();
        await Assert.That(result.Output).IsEqualTo(CssGenerator.Generate(Parse(Valid)));
        var missing = await box.Run("-c", "absent.yaml");
        await Assert.That(missing.Code).IsEqualTo(1);
        await Assert.That(missing.Output).IsEmpty();
        var other = Valid.Replace("Arial", "system-ui");
        File.WriteAllText(box.FilePath("別の 設定.yaml"), other);
        var explicitResult = await box.Run("--config", "別の 設定.yaml", "-o", "-");
        await Assert.That(explicitResult.Output).IsEqualTo(CssGenerator.Generate(Parse(other)));
    }

    [Test]
    public async Task ProtectsOutputAndInput()
    {
        using var box = new Sandbox();
        var input = box.FilePath("config.yaml");
        var output = box.FilePath("test.css");
        File.WriteAllText(input, Valid);
        File.WriteAllText(output, "old");
        await Assert.That((await box.Run("-o", output)).Code).IsEqualTo(1);
        await Assert.That(File.ReadAllText(output)).IsEqualTo("old");
        await Assert.That((await box.Run("-o", input, "--overwrite")).Code).IsEqualTo(1);
        await Assert.That(File.ReadAllText(input)).IsEqualTo(Valid);
        var result = await box.Run("--output", "test.css", "--overwrite");
        await Assert.That(result.Code).IsEqualTo(0);
        await Assert.That(result.Output.TrimEnd()).IsEqualTo(output);
        var bytes = Encoding.UTF8.GetBytes(CssGenerator.Generate(Parse(Valid)));
        await Assert.That(File.ReadAllBytes(output).SequenceEqual(bytes)).IsTrue();
        File.WriteAllText(input, "groups: [");
        await Assert.That((await box.Run("-o", output, "--overwrite")).Code).IsEqualTo(1);
        await Assert.That(File.ReadAllBytes(output).SequenceEqual(bytes)).IsTrue();
        await Assert.That(Directory.GetFiles(box.FilePath(".")).Length).IsEqualTo(2);
    }

    [Test]
    public async Task MissingFontsFailBeforeOutput()
    {
        using var box = new Sandbox();
        string name = Guid.NewGuid().ToString("N");
        File.WriteAllText(box.FilePath("config.yaml"), Valid.Replace("Regular", name));
        var result = await box.Run("--check-fonts");
        await Assert.That(result.Code).IsEqualTo(1);
        await Assert.That(result.Error).Contains(name);
        await Assert.That(result.Output).IsEmpty();
        var search = await box.Run("inspect", name);
        await Assert.That(search.Code).IsEqualTo(0);
        await Assert.That(search.Output).IsEmpty();
        await Assert.That(search.Error).Contains("見つかりません");
    }

    [Test]
    [Arguments("--help", 0)]
    [Arguments("--version", 0)]
    [Arguments("--unknown", 2)]
    [Arguments("--overwrite", 2)]
    [Arguments("--check-fonts", 1)]
    public async Task ExitCodes(string arg, int expected)
    {
        using var box = new Sandbox();
        var result = await box.Run(arg);
        await Assert.That(result.Code).IsEqualTo(expected);
        if (expected == 0)
        {
            await Assert.That(result.Output).IsNotEmpty();
        }
        else
        {
            await Assert.That(result.Error).IsNotEmpty();
        }
    }
}
