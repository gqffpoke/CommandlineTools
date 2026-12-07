using System.Diagnostics;
using System.Text;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>7-Zipや <c>cjxl</c> などの外部コマンドを起動し、出力と終了状態を取得します。</summary>
internal static class ProcessRunner
{
    /// <summary>外部コマンドを実行し、呼び出し元のスレッドで完了を待ちます。</summary>
    /// <remarks>Windows Shellを使うアーカイブ確定処理が同じSTAスレッドで続行できるよう、同期的に待機します。</remarks>
    /// <inheritdoc cref="RunToolAsync(string, string, CancellationToken, string[])"/>
    internal static string RunTool(string executable, string directory, CancellationToken token, params string[] arguments) =>
        RunToolAsync(executable, directory, token, arguments).GetAwaiter().GetResult();

    /// <summary>外部コマンドを実行し、標準出力と標準エラーを非同期で読み取ります。</summary>
    /// <param name="executable">起動する実行ファイルのパスです。</param>
    /// <param name="directory">外部コマンドの作業ディレクトリです。</param>
    /// <param name="token">外部コマンドの実行を中断するためのトークンです。</param>
    /// <param name="arguments">シェルを介さず個別に渡すコマンドライン引数です。</param>
    /// <returns>終了コードが0のときの標準出力です。出力がなければ空文字列を返します。</returns>
    /// <remarks>標準入力は起動直後に閉じます。キャンセル時はプロセスツリーの停止を要求し、終了と出力の読み取りを待ちます。</remarks>
    /// <exception cref="IOException">プロセスが0以外の終了コードを返したか、入出力の読み取りに失敗しました。</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">プロセスの起動または停止の要求に失敗しました。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によって実行が中断されました。</exception>
    internal static async Task<string> RunToolAsync(
        string executable, string directory, CancellationToken token, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        token.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = start };
        process.Start();
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // 終了確認から停止要求までの間に自然終了した。
            }
            await process.WaitForExitAsync();
            await Task.WhenAll(output, errors);
            throw;
        }

        var stdout = await output;
        var stderr = await errors;
        if (process.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim();
            throw new IOException($"{Path.GetFileName(executable)} が終了コード {process.ExitCode} を返しました。 {details}");
        }
        return stdout;
    }
}
