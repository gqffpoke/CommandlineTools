namespace Convert_ToCb7.Tests;

public sealed class CliTests
{
    [Test]
    [Arguments("--help")]
    [Arguments("-h")]
    public async Task HelpListsConversionOptions(string optionName)
    {
        using var s = new Sandbox();
        var result = await s.Cli("archive", optionName);
        await Assert.That(result.Error).IsEmpty();
        await Assert.That(result.Output).Contains("最初の入力パスの前");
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
        var result = await s.Cli("archive", "--dry-run", option, value, ".");
        await Assert.That(result.Code).IsEqualTo(2);
        await Assert.That(result.Error).Contains(option);
        await Assert.That(result.Output).IsEmpty();
    }

    [Test]
    public async Task MissingAndUnsupportedPathsHaveDifferentExitCodes()
    {
        using var s = new Sandbox();
        await Assert.That((await s.Cli("archive", "--dry-run", "missing.zip")).Code).IsEqualTo(1);
        File.WriteAllText(s.At("a.txt"), "");
        await Assert.That((await s.Cli("archive", "--dry-run", "a.txt")).Code).IsEqualTo(2);
        await Assert.That((await s.Cli("archive", "--dry-run", ".")).Code).IsEqualTo(0);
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

        var result = await s.Cli("archive", "--dry-run", "--seven-zip", "missing", ".", "a.ZIP");
        await Assert.That(result.Code).IsEqualTo(0);
        var expected = names.Select(name => Path.GetFullPath(s.At(name)))
            .Select(path => $"{path} → {Path.ChangeExtension(path, ".cb7")}");
        await Assert.That(result.Output.TrimEnd()).IsEqualTo(string.Join(Environment.NewLine, expected));
        var included = await s.Cli("archive", "--dry-run", "--include-cb7", ".");
        await Assert.That(included.Output).Contains(s.At("z.cb7"));
    }

    [Test]
    public async Task OutputPathsAreCheckedBeforeConversion()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.At("a.zip"), "");
        File.WriteAllText(s.At("a.rar"), "");
        var collision = await s.Cli("archive", "--dry-run", ".");
        await Assert.That(collision.Code).IsEqualTo(1);
        await Assert.That(collision.Error).Contains("衝突");
        await Assert.That((await s.Cli("archive", "--dry-run", "--output", "a.zip", "a.zip")).Code).IsEqualTo(2);
        var custom = await s.Cli("archive", "--dry-run", "--output", "sub/out.bin", "a.zip");
        await Assert.That(custom.Output.Trim()).IsEqualTo($"{s.At("a.zip")} → {s.At(@"sub\out.bin")}");
        await Assert.That(Directory.Exists(s.At("sub"))).IsFalse();
    }

    [Test]
    public async Task RootHelpListsOnlyAvailableCommands()
    {
        using var s = new Sandbox();
        foreach (string[] args in new string[][] { [], ["-h"], ["--help"] })
        {
            var result = await s.Cli(args);
            await Assert.That(result.Code).IsEqualTo(0);
            await Assert.That(result.Error).IsEmpty();
            await Assert.That(result.Output).Contains("archive");
            await Assert.That(result.Output).DoesNotContain("directory");
            await Assert.That(result.Output).DoesNotContain("--jobs");
        }
    }

    [Test]
    public async Task BothVersionFormsReportTheSameVersion()
    {
        using var s = new Sandbox();
        var root = await s.Cli("--version");
        var archive = await s.Cli("archive", "--version");
        await Assert.That(root.Code).IsEqualTo(0);
        await Assert.That(archive.Code).IsEqualTo(0);
        await Assert.That(root.Error).IsEmpty();
        await Assert.That(archive.Error).IsEmpty();
        await Assert.That(Version.TryParse(root.Output.Trim(), out _)).IsTrue();
        await Assert.That(archive.Output).IsEqualTo(root.Output);
    }

    [Test]
    public async Task UnknownCommandAndLegacyInputDoNotStartConversion()
    {
        using var s = new Sandbox();
        s.InstallEncoderStub();
        File.WriteAllText(s.At("detect-tool-start"), "");
        s.Zip("book.zip", ("page.png", [1, 2, 3]));
        var tool = s.At("cjxl.exe");
        string[][] calls =
        [
            ["unknown", "--seven-zip", tool, "book.zip"],
            ["--seven-zip", tool, "book.zip"],
            ["book.zip"]
        ];
        foreach (var args in calls)
        {
            var result = await s.Cli(args);
            await Assert.That(result.Error).IsEmpty();
            await Assert.That(result.Output).Contains("archive");
            await Assert.That(File.Exists(s.At("tool-started"))).IsFalse();
            await Assert.That(File.Exists(s.At("book.cb7"))).IsFalse();
            await Assert.That(File.Exists(s.At("book.zip"))).IsTrue();
        }
    }

    [Test]
    public async Task ArchiveRequiresInputAndValidOptions()
    {
        using var s = new Sandbox();
        foreach (string[] args in new string[][] { [], ["--unknown"], ["--jobs", "x"], ["--output"] })
        {
            var result = await s.Cli(["archive", .. args]);
            await Assert.That(result.Code).IsEqualTo(2);
            await Assert.That(result.Output).IsEmpty();
            await Assert.That(result.Error).Contains(args.Length == 0 ? "archive --help" : args[0].TrimStart('-'));
        }
    }

    [Test]
    public async Task DryRunCombinesPositionalAndEscapedPathsWithoutTools()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.At("a.zip"), "");
        File.WriteAllText(s.At("-b.rar"), "");
        var result = await s.Cli("archive", "--dry-run", "--jobs", "2", "--seven-zip", "missing",
            "a.zip", "--", "-b.rar");
        await Assert.That(result.Code).IsEqualTo(0);
        await Assert.That(result.Output).Contains(s.At("a.cb7"));
        await Assert.That(result.Output).Contains(s.At("-b.cb7"));
        var misplaced = await s.Cli("archive", "--dry-run", "a.zip", "--verbose");
        await Assert.That(misplaced.Code).IsEqualTo(1);
        await Assert.That(misplaced.Error).Contains("--verbose");
    }

    [Test]
    public async Task InformationalCallsAndPlanningDoNotStartTools()
    {
        using var s = new Sandbox();
        s.InstallEncoderStub();
        File.WriteAllText(s.At("detect-tool-start"), "");
        Directory.CreateDirectory(s.At("empty"));
        File.WriteAllText(s.At("book.zip"), "");
        var tool = s.At("cjxl.exe");
        string[][] calls =
        [
            ["--help"],
            ["--version"],
            ["archive", "--help"],
            ["archive", "--version"],
            ["archive", "--seven-zip", tool, "empty"],
            ["archive", "--seven-zip", tool, "--dry-run", "book.zip"]
        ];
        foreach (var args in calls)
        {
            var result = await s.Cli(args);
            await Assert.That(result.Code).IsEqualTo(0).Because(result.Error);
            await Assert.That(File.Exists(s.At("tool-started"))).IsFalse();
        }
    }
}
