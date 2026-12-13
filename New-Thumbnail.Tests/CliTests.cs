using System.Diagnostics;
using System.Text;

namespace New_Thumbnail.Tests;

public sealed class CliTests
{
    private static readonly string Executable = Environment.GetEnvironmentVariable("THUMBNAIL_TEST_EXE")
        ?? Path.Combine(AppContext.BaseDirectory, "New-Thumbnail.exe");

    private sealed class Sandbox : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("Thumbnail-");
        internal string FilePath(string name) => Path.Combine(root.FullName, name);

        internal async Task<(int Code, string Output, string Error)> Run(string[] args, bool tools = true,
            string? executable = null)
        {
            var start = new ProcessStartInfo(executable ?? Executable)
            {
                WorkingDirectory = root.FullName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            foreach (var arg in args)
            {
                start.ArgumentList.Add(arg);
            }

            if (!tools)
            {
                start.Environment["PATH"] = root.FullName;
            }

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
            }
            catch (TimeoutException)
            {
                process.Kill(true);
                await process.WaitForExitAsync();
                throw;
            }

            return (process.ExitCode, await output, await error);
        }

        public void Dispose() => root.Delete(true);
    }

    private static readonly string[] Layout = ["-c", "2", "-r", "2", "-w", "240", "-g", "2", "-m", "1", "-d", "1",];

    [Test]
    public async Task HelpAndInvalidJobs()
    {
        using var box = new Sandbox();
        var help = await box.Run(["--help",]);
        await Assert.That(help.Output).Contains("--jobs");
        foreach (var value in new[] { "0", "-1", "9", "1.5", "xyz", })
        {
            var result = await box.Run([.. Layout, "-j", value, ".",]);
            await Assert.That(result.Code).IsEqualTo(2);
            await Assert.That(result.Output).IsEqualTo("");
        }
    }

    [Test]
    public async Task ToolsAreRequiredOnlyForPendingConversions()
    {
        using var box = new Sandbox();
        foreach (var name in new[] { "a.mp4", "b.mp4", })
        {
            File.WriteAllText(box.FilePath(name), "");
            File.WriteAllText(box.FilePath(name + ".jxl"), "old");
        }

        var skip = await box.Run([.. Layout, "--jobs", "8", ".", "a.mp4",], false);
        await Assert.That(skip.Code).IsEqualTo(0);
        await Assert.That(skip.Error).Contains("スキップ 2 件");
        await Assert.That(skip.Output).IsEqualTo("");
        var missing = await box.Run([.. Layout, "--jobs", "2", "--overwrite", ".",], false);
        await Assert.That(missing.Code).IsEqualTo(1);
        await Assert.That(missing.Error.Split("ffmpeg.exe").Length).IsEqualTo(2);
        await Assert.That(File.ReadAllText(box.FilePath("a.mp4.jxl"))).IsEqualTo("old");

        // 両ツールの探索完了前にプロセスを起動しないことも確認する。
        File.WriteAllText(box.FilePath("ffmpeg.exe"), "");
        var probe = await box.Run([.. Layout, "--jobs", "2", "--overwrite", ".",], false);
        await Assert.That(probe.Code).IsEqualTo(1);
        await Assert.That(probe.Error.Split("ffprobe.exe").Length).IsEqualTo(2);
    }

    [Test]
    public async Task OverwriteKeepsExistingImageOnEncoderFailure()
    {
        using var box = new Sandbox();
        var source = box.FilePath("invalid.mp4");
        var destination = source + ".jxl";
        File.WriteAllText(source, "invalid");
        File.WriteAllText(destination, "previous");
        var job = new VideoJob(source, destination, false);
        var options = new SheetOptions(1, 1, 0, 0, 100, 1);
        var video = new VideoInfo(0, 0, 1, 1);
        try
        {
            await ContactSheet.GenerateAsync("ffmpeg.exe", job, video, options, true,
                Console.Error.WriteLine, CancellationToken.None);
            throw new InvalidOperationException("壊れた動画で生成が成功しました。");
        }
        catch (IOException error)
        {
            await Assert.That(error.Message).Contains("ffmpeg.exe");
        }

        await Assert.That(File.ReadAllText(destination)).IsEqualTo("previous");
        await Assert.That(Directory.GetDirectories(box.FilePath("."), ".new-thumbnail-*").Length).IsEqualTo(0);
    }

    [Test]
    public async Task MixedBatchPreservesOutputAndContinuesAfterFailures()
    {
        using var box = new Sandbox();
        var video = box.FilePath("日本語 [1].mp4");
        var create = await box.Run(["-v", "error", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=4",
            "-t", "2", "-c:v", "libx264", "-g", "2", video,], executable: "ffmpeg.exe");
        await Assert.That(create.Code).IsEqualTo(0);
        File.Copy(video, box.FilePath("last.mp4"));
        File.WriteAllText(box.FilePath("bad.mp4"), "bad");
        File.WriteAllText(box.FilePath("bad2.mp4"), "bad");
        File.WriteAllText(box.FilePath("bad.mp4.jxl"), "old");
        var result = await box.Run([.. Layout, "-j", "4", "--overwrite", video, "bad.mp4", "bad2.mp4", "last.mp4", video,]);
        await Assert.That(result.Code).IsEqualTo(1);
        await Assert.That(result.Output).IsEqualTo($"{video}.jxl{Environment.NewLine}{box.FilePath("last.mp4.jxl")}{Environment.NewLine}");
        await Assert.That(result.Error).Contains("成功 2 件、スキップ 0 件、失敗 2 件");
        await Assert.That(result.Error.Contains('\u001b')).IsFalse();
        await Assert.That(File.ReadAllText(box.FilePath("bad.mp4.jxl"))).IsEqualTo("old");
        await Assert.That(Directory.GetDirectories(box.FilePath("."), ".new-thumbnail-*").Length).IsEqualTo(0);

        var mixed = await box.Run([.. Layout, "--jobs", "2", ".",]);
        await Assert.That(mixed.Error).Contains("成功 0 件、スキップ 3 件、失敗 1 件");
    }
}
