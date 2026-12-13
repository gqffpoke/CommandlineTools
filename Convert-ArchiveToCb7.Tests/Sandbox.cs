using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace Convert_ArchiveToCb7.Tests;

internal sealed class Sandbox : IDisposable
{
    internal const string SevenZip = @"C:\Program Files\7-Zip\7z.exe";
    internal string Root { get; } = Directory.CreateTempSubdirectory("Cb7Tests-").FullName;
    internal string At(string name) => Path.Combine(Root, name);
    internal static string ToolStub => Path.Combine(AppContext.BaseDirectory, "ToolStub.exe");

    internal void InstallEncoderStub()
    {
        File.Copy(ToolStub, At("cjxl.exe"));
        foreach (var extension in new[] { ".dll", ".deps.json", ".runtimeconfig.json" })
        {
            File.Copy(Path.ChangeExtension(ToolStub, extension), At("ToolStub" + extension));
        }
    }

    internal static void RequireTools()
    {
        Skip.Unless(File.Exists(SevenZip), "7-Zip が必要です。");
        RequireEncoder();
    }

    internal static void RequireEncoder()
    {
        Skip.Unless((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Any(dir => File.Exists(Path.Combine(dir.Trim().Trim('"'), "cjxl.exe"))), "cjxl が必要です。");
    }

    internal void Zip(string name, params (string Path, byte[] Data)[] files)
    {
        using var zip = ZipFile.Open(At(name), ZipArchiveMode.Create);
        foreach (var file in files)
        {
            using var stream = zip.CreateEntry(file.Path).Open();
            stream.Write(file.Data);
        }
    }

    internal Task<(int Code, string Output, string Error)> Cli(params string[] args) =>
        Run(Path.Combine(AppContext.BaseDirectory, "Convert-ArchiveToCb7.exe"), args);

    internal async Task<(int Code, string Output, string Error)> Run(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        start.Environment["TEMP"] = Root;
        start.Environment["TMP"] = Root;
        if (File.Exists(At("cjxl.exe")))
        {
            start.Environment["PATH"] = Root;
        }
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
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

    internal async Task AssertClean()
    {
        await Assert.That(Directory.GetDirectories(Root, "cb7-work-*")).IsEmpty();
        await Assert.That(Directory.GetFiles(Root, ".cb7-part-*.tmp", SearchOption.AllDirectories)).IsEmpty();
    }

    public void Dispose() => Directory.Delete(Root, true);
}
