namespace Convert_ToCb7.Tests;

public sealed class ArchiveConversionTests
{
    [Test]
    public async Task TiesKeepOriginalThenPreferLosslessAndPreserveJxlCasingRules()
    {
        Skip.Unless(File.Exists(Sandbox.SevenZip), "7-Zip が必要です。");
        using var s = new Sandbox();
        s.InstallEncoderStub();
        s.Zip("book.zip", ("a.png", [1, 2]), ("b.png", [3, 4, 5]), ("c.JXL", [6, 7, 8]));
        var result = await s.Cli("archive", "--keep-source", "--jobs", "2", "book.zip");
        await Assert.That(result.Code).IsEqualTo(0).Because(result.Error);
        var extract = await s.Run(Sandbox.SevenZip, "x", "-oextracted", "book.cb7");
        await Assert.That(extract.Code).IsEqualTo(0);
        var names = Directory.GetFiles(s.At("extracted")).Select(Path.GetFileName).Order();
        await Assert.That(string.Join(",", names)).IsEqualTo("a.png,b.jxl,c.jxl");
        await Assert.That(File.ReadAllBytes(s.At("extracted/a.png"))[0]).IsEqualTo((byte)1);
        await Assert.That(File.ReadAllBytes(s.At("extracted/b.jxl"))[0]).IsEqualTo((byte)10);
        await s.AssertClean();
    }

    [Test]
    public async Task EncryptedZipIsRejectedBeforePublication()
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        File.WriteAllText(s.At("note.txt"), "private");
        var zip = await s.Run(Sandbox.SevenZip, "a", "-tzip", "-ptest", "book.zip", "note.txt");
        await Assert.That(zip.Code).IsEqualTo(0);
        var result = await s.Cli("archive", "--keep-source", "book.zip");
        await Assert.That(result.Code).IsEqualTo(1);
        await Assert.That(result.Error).Contains("暗号化");
        await Assert.That(File.Exists(s.At("book.cb7"))).IsFalse();
        await s.AssertClean();
    }

    [Test]
    public async Task RetriesJpegReconstructionFailureOnlyWhenRequested()
    {
        Skip.Unless(File.Exists(Sandbox.SevenZip), "7-Zip が必要です。");
        using var s = new Sandbox();
        s.InstallEncoderStub();
        s.Zip("book.zip", ("page.jpg", [1, 2, 3]));
        var failure = await s.Cli("archive", "--keep-source", "book.zip");
        await Assert.That(failure.Code).IsEqualTo(1);
        await Assert.That(failure.Error).Contains("JPEG bitstream reconstruction");
        await Assert.That(File.Exists(s.At("book.cb7"))).IsFalse();
        var retry = await s.Cli("archive", "--keep-source", "--retry-without-jpeg-reconstruction", "book.zip");
        await Assert.That(retry.Code).IsEqualTo(0).Because(retry.Error);
        await Assert.That(retry.Error).Contains("再試行");
        var extract = await s.Run(Sandbox.SevenZip, "x", "-oextracted", "book.cb7");
        await Assert.That(extract.Code).IsEqualTo(0);
        await Assert.That(File.ReadAllBytes(s.At("extracted/page.jxl")).SequenceEqual(new byte[] { 42 })).IsTrue();
        await s.AssertClean();
    }

    [Test]
    public async Task ConvertsImageAndPreservesOtherEntriesAndSource()
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        byte[] ppm = [.. "P6\n64 64\n255\n"u8, .. new byte[64 * 64 * 3]];
        s.Zip("book.cbz", ("章/page.ppm", ppm), ("notes.txt", "hello"u8.ToArray()), ("empty/", []));
        var source = File.ReadAllBytes(s.At("book.cbz"));
        var result = await s.Cli("archive", "--keep-source", "--verbose", "--output", "out/book.cb7", "book.cbz");
        await Assert.That(result.Code).IsEqualTo(0).Because(result.Error);
        await Assert.That(result.Output.Trim()).IsEqualTo(s.At(@"out\book.cb7"));
        await Assert.That(result.Error).Contains("page.ppm");
        await Assert.That(File.ReadAllBytes(s.At("book.cbz")).SequenceEqual(source)).IsTrue();
        var extract = await s.Run(Sandbox.SevenZip, "x", "-oextracted", "out/book.cb7");
        await Assert.That(extract.Code).IsEqualTo(0);
        await Assert.That(File.ReadAllText(s.At("extracted/notes.txt"))).IsEqualTo("hello");
        await Assert.That(Directory.Exists(s.At("extracted/empty"))).IsTrue();
        await Assert.That(File.Exists(s.At("extracted/章/page.ppm"))).IsFalse();
        var jxl = File.ReadAllBytes(s.At("extracted/章/page.jxl"));
        await Assert.That(jxl.Length).IsBetween(1, ppm.Length - 1);
        await s.AssertClean();
    }

    [Test]
    public async Task FailedImageConversionProtectsExistingOutputAndContinues()
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        s.Zip("bad.zip", ("bad.jpg", [1, 2]));
        var before = File.ReadAllBytes(s.At("bad.zip"));
        File.WriteAllText(s.At("bad.cb7"), "old");
        s.Zip("good.zip", ("notes.txt", [42]));
        var result = await s.Cli("archive", "--keep-source", "bad.zip", "good.zip");
        await Assert.That(result.Code).IsEqualTo(1);
        await Assert.That(result.Output.Trim()).IsEqualTo(s.At("good.cb7"));
        await Assert.That(result.Error).Contains("bad.jpg");
        await Assert.That(File.ReadAllText(s.At("bad.cb7"))).IsEqualTo("old");
        await Assert.That(File.ReadAllBytes(s.At("bad.zip")).SequenceEqual(before)).IsTrue();
        await s.AssertClean();
    }
}
