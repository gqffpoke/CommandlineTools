using System.Diagnostics;
using System.Text;

namespace New_FontOverrideCss.Tests;

/// <summary>独立した作業ディレクトリから通常版またはPublish版を実行する。</summary>
internal sealed class Sandbox : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("FontCss-");
    internal string FilePath(string name) => Path.Combine(root.FullName, name);

    internal async Task<(int Code, string Output, string Error)> Run(params string[] args)
    {
        var executable = Environment.GetEnvironmentVariable("FONT_CSS_TEST_EXE")
            ?? Path.Combine(AppContext.BaseDirectory, "New-FontOverrideCss.exe");
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = root.FullName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start)!;
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
            await copy;
            return (process.ExitCode, new UTF8Encoding(false, true).GetString(output.ToArray()), await error);
        }
        catch (TimeoutException)
        {
            process.Kill(true);
            throw;
        }
    }

    public void Dispose() => root.Delete(true);
}
