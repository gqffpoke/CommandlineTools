namespace Convert_ArchiveToCb7.Tests;

public sealed class CliTests
{
    [Test]
    public async Task HelpListsConversionOptions()
    {
        using var s = new Sandbox();
        var result = await s.Cli("--help");
        await Assert.That(result.Code).IsEqualTo(0);
        foreach (var option in new[] { "--jobs", "--output", "--dry-run", "--verbose", "--include-cb7",
                     "--keep-source", "--seven-zip", "--retry-without-jpeg-reconstruction" })
        {
            await Assert.That(result.Output).Contains(option);
        }
    }

    [Test]
    [Arguments("--jobs", "0")]
    [Arguments("--jobs", "-1")]
    [Arguments("--output", "out.cb7")]
    public async Task RejectsInvalidDirectoryOptions(string option, string value)
    {
        using var s = new Sandbox();
        var result = await s.Cli("--dry-run", option, value, ".");
        await Assert.That(result.Code).IsEqualTo(2);
        await Assert.That(result.Error).Contains(option);
        await Assert.That(result.Output).IsEmpty();
    }

    [Test]
    public async Task MissingAndUnsupportedPathsHaveDifferentExitCodes()
    {
        using var s = new Sandbox();
        await Assert.That((await s.Cli("--dry-run", "missing.zip")).Code).IsEqualTo(1);
        File.WriteAllText(s.At("a.txt"), "");
        await Assert.That((await s.Cli("--dry-run", "a.txt")).Code).IsEqualTo(2);
        await Assert.That((await s.Cli("--dry-run", ".")).Code).IsEqualTo(0);
    }

    [Test]
    public async Task RecursiveSearchFiltersSortsAndDeduplicates()
    {
        using var s = new Sandbox();
        Directory.CreateDirectory(s.At("sub"));
        string[] names = ["a.ZIP", "b.cbz", "c.7z", "d.rar", "sub/e.cbr"];
        foreach (var name in names.Append("z.cb7").Append("skip.txt"))
        {
            File.WriteAllText(s.At(name), "");
        }

        var result = await s.Cli("--dry-run", "--seven-zip", "missing", ".", "a.ZIP");
        await Assert.That(result.Code).IsEqualTo(0);
        var expected = names.Select(name => Path.GetFullPath(s.At(name)))
            .Select(path => $"{path} → {Path.ChangeExtension(path, ".cb7")}");
        await Assert.That(result.Output.TrimEnd()).IsEqualTo(string.Join(Environment.NewLine, expected));
        var included = await s.Cli("--dry-run", "--include-cb7", ".");
        await Assert.That(included.Output).Contains(s.At("z.cb7"));
    }

    [Test]
    public async Task OutputPathsAreCheckedBeforeConversion()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.At("a.zip"), "");
        File.WriteAllText(s.At("a.rar"), "");
        var collision = await s.Cli("--dry-run", ".");
        await Assert.That(collision.Code).IsEqualTo(1);
        await Assert.That(collision.Error).Contains("衝突");
        await Assert.That((await s.Cli("--dry-run", "--output", "a.zip", "a.zip")).Code).IsEqualTo(2);
        var custom = await s.Cli("--dry-run", "--output", "sub/out.bin", "a.zip");
        await Assert.That(custom.Output.Trim()).IsEqualTo($"{s.At("a.zip")} → {s.At(@"sub\out.bin")}");
        await Assert.That(Directory.Exists(s.At("sub"))).IsFalse();
    }
}
