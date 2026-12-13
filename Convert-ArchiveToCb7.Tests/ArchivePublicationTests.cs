using System.Diagnostics;
using Convert_ArchiveToCb7.Archives;
using Convert_ArchiveToCb7.Images;
using Convert_ArchiveToCb7.Infrastructure;

namespace Convert_ArchiveToCb7.Tests;

[NotInParallel]
public sealed class ArchivePublicationTests
{
    private static void Convert(Sandbox s, string input, string output, bool keep, Action<string> recycle,
        string sevenZip = Sandbox.SevenZip, CancellationToken token = default)
    {
        var job = new ArchiveJob(s.At(input), s.At(output), input.EndsWith(".cb7", StringComparison.Ordinal) ? ["7z"] : ["zip"]);
        var converter = new ArchiveConverter(sevenZip, new ImageConverter(1, false, false, token), false, keep)
        {
            Recycle = recycle
        };
        ArchiveProgress.Run(job.Source, 1, 1, progress => converter.ConvertArchive(job, progress, token));
    }

    private static async Task CreateCb7(Sandbox s)
    {
        File.WriteAllText(s.At("note.txt"), "original");
        var result = await s.Run(Sandbox.SevenZip, "a", "-t7z", "book.cb7", "note.txt");
        await Assert.That(result.Code).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ReplacesOutputBeforeRetiringSource(bool cb7, bool keep)
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        var input = cb7 ? "book.cb7" : "book.zip";
        if (cb7)
        {
            await CreateCb7(s);
        }
        else
        {
            s.Zip(input, ("note.txt", [42]));
        }

        var original = File.ReadAllBytes(s.At(input));
        File.WriteAllText(s.At("out.cb7"), "previous");
        var retired = new List<string>();
        Convert(s, input, "out.cb7", keep, path =>
        {
            retired.Add(Path.GetFileName(path));
            File.Move(path, path + ".old");
        });

        var preserve = keep && !cb7;
        await Assert.That(string.Join(",", retired)).IsEqualTo(preserve ? "out.cb7" : $"out.cb7,{input}");
        await Assert.That(File.ReadAllText(s.At("out.cb7.old"))).IsEqualTo("previous");
        await Assert.That(File.Exists(s.At(input))).IsEqualTo(preserve);
        await Assert.That(File.ReadAllBytes(s.At(preserve ? input : input + ".old")).SequenceEqual(original)).IsTrue();
        await Assert.That((await s.Run(Sandbox.SevenZip, "t", "out.cb7")).Code).IsEqualTo(0);
        await s.AssertClean();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RecycleFailureLeavesInputAndDoesNotUndoPublishedOutput(bool failOnOutput)
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        s.Zip("book.zip", ("a.txt", [1]));
        if (failOnOutput)
        {
            File.WriteAllText(s.At("out.cb7"), "old");
        }

        await Assert.That(() => Convert(s, "book.zip", "out.cb7", false, _ => throw new IOException("blocked")))
            .Throws<IOException>();
        await Assert.That(File.Exists(s.At("book.zip"))).IsTrue();
        if (failOnOutput)
        {
            await Assert.That(File.ReadAllText(s.At("out.cb7"))).IsEqualTo("old");
        }
        else
        {
            await Assert.That((await s.Run(Sandbox.SevenZip, "t", "out.cb7")).Code).IsEqualTo(0);
        }

        await s.AssertClean();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task FailedFinalMoveRetainsStagedArchiveOnlyForSamePath(bool samePath)
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        await CreateCb7(s);
        var output = samePath ? "book.cb7" : "out.cb7";
        if (!samePath)
        {
            File.WriteAllText(s.At(output), "old");
        }

        await Assert.That(() => Convert(s, "book.cb7", output, true, path =>
        {
            File.Move(path, path + ".old");
            File.WriteAllText(path, "concurrent writer");
        })).Throws<IOException>();
        await Assert.That(File.ReadAllText(s.At(output))).IsEqualTo("concurrent writer");
        await Assert.That(File.Exists(s.At(output + ".old"))).IsTrue();
        if (samePath)
        {
            var staged = Directory.GetFiles(s.Root, ".cb7-part-*.tmp").Single();
            await Assert.That((await s.Run(Sandbox.SevenZip, "t", staged)).Code).IsEqualTo(0);
        }
        else
        {
            await Assert.That(File.Exists(s.At("book.cb7"))).IsTrue();
            await s.AssertClean();
        }
    }

    [Test]
    public async Task SamePathRetiresOldCb7EvenWithKeepSource()
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        await CreateCb7(s);
        var original = File.ReadAllBytes(s.At("book.cb7"));
        Convert(s, "book.cb7", "book.cb7", true, path => File.Move(path, s.At("retired")));
        await Assert.That(File.ReadAllBytes(s.At("retired")).SequenceEqual(original)).IsTrue();
        await Assert.That((await s.Run(Sandbox.SevenZip, "t", "book.cb7")).Code).IsEqualTo(0);
        await s.AssertClean();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task InterruptedVerificationProtectsBothFiles(bool cancel)
    {
        Sandbox.RequireTools();
        using var s = new Sandbox();
        s.Zip("book.zip", ("a.txt", [1]));
        var original = File.ReadAllBytes(s.At("book.zip"));
        File.WriteAllText(s.At("out.cb7"), "previous");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        if (cancel)
        {
            File.WriteAllText(s.At("wait"), "");
        }

        var conversion = Task.Run(() => Convert(s, "book.zip", "out.cb7", false,
            _ => throw new InvalidOperationException("Unexpected recycle"), Sandbox.ToolStub, stop.Token));
        if (cancel)
        {
            while (!File.Exists(s.At("started")) && !conversion.IsCompleted)
            {
                await Task.Delay(20);
            }

            if (conversion.IsCompleted)
            {
                await conversion;
                throw new InvalidOperationException("Verification never blocked.");
            }

            var marker = File.ReadAllLines(s.At("started"));
            using var worker = Process.GetProcessById(int.Parse(marker[0]));
            var competing = await s.Cli("--keep-source", "--output", "out.cb7", "book.zip");
            await stop.CancelAsync();
            await Assert.That(async () => await conversion).Throws<OperationCanceledException>();
            await Assert.That(competing.Code).IsEqualTo(1);
            await Assert.That(competing.Error).Contains("別の処理が同じ出力先を使用");
            await Assert.That(worker.HasExited).IsTrue();
            await Assert.That(Directory.Exists(marker[1])).IsFalse();
        }
        else
        {
            await Assert.That(async () => await conversion).Throws<ToolExitException>();
        }

        await Assert.That(File.ReadAllBytes(s.At("book.zip")).SequenceEqual(original)).IsTrue();
        await Assert.That(File.ReadAllText(s.At("out.cb7"))).IsEqualTo("previous");
        await s.AssertClean();
    }
}
