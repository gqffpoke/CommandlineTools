using System.Diagnostics;
using System.Text;

namespace New_Thumbnail.Infrastructure;

/// <summary>PATH上の外部ツールを探し、シェルを介さずに実行します。</summary>
internal static class ProcessRunner
{
    /// <summary>PATHの順に指定した実行ファイルを検索します。</summary>
    /// <param name="name">検索する実行ファイルの名前です。</param>
    /// <returns>最初に見つかった実行ファイルの絶対パスです。</returns>
    /// <exception cref="FileNotFoundException">指定したファイルがPATH上に見つかりません。</exception>
    internal static string FindOnPath(string name)
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var folder in folders)
        {
            var candidate = Path.Combine(folder.Trim('"'), name);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new FileNotFoundException($"PATHに{name}が見つかりません。");
    }

    /// <summary>外部ツールを起動し、標準出力と標準エラーを並行して読み取ります。</summary>
    /// <param name="executable">実行ファイルの絶対パスです。</param>
    /// <param name="directory">ツールの作業フォルダーです。</param>
    /// <param name="arguments">ツールに個別に渡す引数です。</param>
    /// <param name="token">外部ツールの実行を中断するためのトークンです。</param>
    /// <returns>UTF-8で読み取った標準出力です。標準出力がなければ空文字列です。</returns>
    /// <remarks>標準入力は起動直後に閉じます。中断時はプロセスツリーを停止し、終了と出力の読み取りを待ちます。</remarks>
    /// <exception cref="IOException">ツールがエラーで終了したか、ツールとの入出力に失敗しました。</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">ツールの起動または停止に失敗しました。</exception>
    /// <exception cref="OperationCanceledException">外部ツールの実行が中断されました。</exception>
    internal static string Run(string executable, string directory, IReadOnlyList<string> arguments,
        CancellationToken token) =>
        RunAsync(executable, directory, arguments, token).GetAwaiter().GetResult();

    private static async Task<string> RunAsync(
        string executable, string directory, IReadOnlyList<string> arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        token.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = start, };
        process.Start();
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // 停止要求の前に終了していました。
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            throw;
        }

        var output = await stdout.ConfigureAwait(false);
        var errors = await stderr.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(errors) ? output.Trim() : errors.Trim();
            throw new IOException($"{Path.GetFileName(executable)} が終了コード {process.ExitCode} を返しました。 {details}");
        }

        return output;
    }
}
