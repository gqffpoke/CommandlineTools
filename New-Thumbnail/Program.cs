using System.Text;
using ConsoleAppFramework;
using New_Thumbnail.Infrastructure;
using static New_Thumbnail.Infrastructure.ConsoleOutput;

namespace New_Thumbnail;

/// <summary>CLIの引数と出力を設定し、対象の動画を順に処理します。</summary>
internal static class Program
{
    private static void Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        ConsoleApp.LogError = message =>
        {
            Log($"エラー {message}");
            Environment.ExitCode = 2;
        };

        if (args.Length == 0)
        {
            ConsoleApp.LogError("入力パスを指定してください。使い方は --help で表示します。");
            return;
        }

        if (args is [var option,] && string.Equals(option, "-v", StringComparison.OrdinalIgnoreCase))
        {
            args[0] = "--version";
        }

        ConsoleApp.Run(args, Run);
    }

    /// <summary>
    ///     動画の場面を時系列順に並べたJPEG XLを作成します。列数、行数、完成幅はコマンドラインまたは ~/.config/new-thumbnail/config で指定してください。
    ///     バージョンは -v または --version で表示します。
    /// </summary>
    /// <param name="context">区切りの -- より後ろに指定された入力パスを受け取るコンテキストです。</param>
    /// <param name="recursive">フォルダー内のサブフォルダーも検索します。</param>
    /// <param name="overwrite">生成に成功したら既存の出力を置き換えます。</param>
    /// <param name="columns">-c, コマの列数です。設定ファイルでも指定できる必須項目です。</param>
    /// <param name="rows">-r, コマの行数です。設定ファイルでも指定できる必須項目です。</param>
    /// <param name="margin">-m, 外周の余白をピクセルで指定します。設定ファイルで省略した場合の既定は9です。</param>
    /// <param name="gap">-g, コマ間の余白をピクセルで指定します。設定ファイルで省略した場合の既定は8です。</param>
    /// <param name="width">-w, 余白込みの完成幅をピクセルで指定します。設定ファイルでも指定できる必須項目です。</param>
    /// <param name="distance">-d, JPEG XLの画質を0から15の距離で指定します。0は可逆で、設定ファイルで省略した場合の既定は1です。</param>
    /// <param name="output">-o, 出力ファイルのパスです。動画ファイル1件を直接指定した場合に使えます。</param>
    /// <param name="paths">入力動画またはフォルダーのパスです。</param>
    /// <returns>成功は <c>0</c>、処理失敗は <c>1</c>、引数の誤りは <c>2</c>、中断は <c>130</c> です。</returns>
    /// <remarks>成功した出力先を標準出力に1行ずつ書きます。進捗や診断は標準エラーに書きます。</remarks>
    [Command("")]
    public static int Run(
        ConsoleAppContext context,
        bool recursive,
        bool overwrite,
        int? columns = null,
        int? rows = null,
        int? margin = null,
        int? gap = null,
        int? width = null,
        double? distance = null,
        string? output = null,
        [Argument] params string[] paths)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += Cancel;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new IOException("このコマンドはWindows用です。");
            }

            var token = cancellation.Token;
            var config = SheetConfig.Read();
            columns ??= config.Columns;
            rows ??= config.Rows;
            width ??= config.Width;
            if (columns is null || rows is null || width is null)
            {
                var missing = new List<string>(3);
                if (columns is null)
                {
                    missing.Add("-c/--columns");
                }

                if (rows is null)
                {
                    missing.Add("-r/--rows");
                }

                if (width is null)
                {
                    missing.Add("-w/--width");
                }

                throw new ArgumentException(
                    $"必須オプションが不足しています。 {string.Join(", ", missing)}。コマンドラインまたは ~/.config/new-thumbnail/config で指定してください。");
            }

            var options = new SheetOptions(
                columns.Value,
                rows.Value,
                margin ?? config.Margin,
                gap ?? config.Gap,
                width.Value,
                distance ?? config.Distance);
            options.Validate();
            var jobs = InputFinder.Find([.. paths, .. context.EscapedArguments,], output, overwrite, recursive, token);

            var completed = 0;
            var skipped = 0;
            var failed = 0;
            string? ffmpeg = null;
            string? ffprobe = null;
            for (var index = 0; index < jobs.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var job = jobs[index];
                try
                {
                    if (InputFinder.OutputExists(job, overwrite) && !overwrite)
                    {
                        skipped++;
                        Log($"スキップ 出力がすでにあります。 {job.Destination}");
                        continue;
                    }
                }
                catch (Exception error) when (IsOperationalError(error))
                {
                    failed++;
                    Log($"エラー {job.Destination} | {error.Message}");
                    continue;
                }

                ffmpeg ??= ProcessRunner.FindOnPath("ffmpeg.exe");
                ffprobe ??= ProcessRunner.FindOnPath("ffprobe.exe");

                try
                {
                    var success = ShowProgress(job.Source, index + 1, jobs.Count, report =>
                    {
                        report("動画情報を取得");
                        var video = VideoProbe.Read(ffprobe, job.Source, token);
                        report("コンタクトシートを生成");
                        return ContactSheet.Generate(ffmpeg, job, video, options, overwrite, token);
                    });
                    if (success)
                    {
                        completed++;
                        Console.WriteLine(job.Destination);
                    }
                    else
                    {
                        skipped++;
                        Log($"スキップ 別の処理が先に出力を確定しました。 {job.Destination}");
                    }
                }
                catch (Exception error) when (IsOperationalError(error))
                {
                    failed++;
                    Log($"エラー {job.Source} | {error.Message}");
                }
            }

            token.ThrowIfCancellationRequested();
            if (jobs.Count == 0)
            {
                Log("対象の動画は見つかりませんでした。");
            }

            Log($"完了 {completed:N0} 件、スキップ {skipped:N0} 件、失敗 {failed:N0} 件");
            return failed == 0 ? 0 : 1;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Log("処理を中断しました。");
            return 130;
        }
        catch (ArgumentException error)
        {
            Log($"エラー {error.Message}");
            return 2;
        }
        catch (Exception error) when (IsOperationalError(error))
        {
            Log($"エラー {error.Message}");
            return 1;
        }
        catch (Exception error)
        {
            Log($"エラー {error}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }

        void Cancel(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            cancellation.Cancel();
        }
    }
}
