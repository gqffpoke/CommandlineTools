using System.Text;
using ConsoleAppFramework;
using New_Thumbnail.Infrastructure;
using static New_Thumbnail.Infrastructure.ConsoleOutput;

namespace New_Thumbnail;

/// <summary>CLIの引数と出力を設定し、対象の動画を並列に処理します。</summary>
internal static class Program
{
    private static async Task Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        ConsoleApp.LogError = message =>
        {
            Log($"エラー {message}");
            Environment.ExitCode = 2;
        };

        await ConsoleApp.RunAsync(args, Run);
    }

    /// <summary>
    ///     動画の場面を時系列順に並べたJPEG XLを作成します。列数、行数、完成幅はコマンドラインまたは ~/.config/new-thumbnail/config で指定してください。
    ///     バージョンは --version で表示します。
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
    /// <param name="jobs">-j, 同時処理する動画数の上限（1～8）。既定は論理プロセッサ数の1/4（1～4）です。</param>
    /// <param name="output">-o, 出力ファイルのパスです。動画ファイル1件を直接指定した場合に使えます。</param>
    /// <param name="paths">入力動画またはフォルダーのパスです。</param>
    /// <returns>成功は <c>0</c>、処理失敗は <c>1</c>、引数の誤りは <c>2</c>、中断は <c>130</c> です。</returns>
    /// <remarks>成功した出力先を標準出力に1行ずつ書きます。進捗や診断は標準エラーに書きます。</remarks>
    [Command("")]
    public static async Task<int> Run(
        ConsoleAppContext context,
        bool recursive,
        bool overwrite,
        int? columns = null,
        int? rows = null,
        int? margin = null,
        int? gap = null,
        int? width = null,
        double? distance = null,
        int? jobs = null,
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
            var limit = ResolveJobs(jobs, config.Jobs, Environment.ProcessorCount);
            var videos = InputFinder.Find([.. paths, .. context.EscapedArguments,], output, overwrite, recursive, token);
            if (videos.Count == 0)
            {
                Log("対象の動画は見つかりませんでした。");
                Log("成功 0 件、スキップ 0 件、失敗 0 件");
                return 0;
            }

            var tools = new Lazy<(string FFmpeg, string FFprobe)>(() =>
                (ProcessRunner.FindOnPath("ffmpeg.exe"), ProcessRunner.FindOnPath("ffprobe.exe")));
            var progress = new BatchProgress(videos);
            using var registration = token.Register(() => progress.Log("処理を中断しています。"));
            var processing = RunBatchAsync(videos.Count, limit, ProcessVideoAsync, token);
            try
            {
                await progress.DisplayAsync(processing);
            }
            catch (Exception) when (processing.IsFaulted)
            {
                foreach (var error in processing.Exception!.Flatten().InnerExceptions.Distinct())
                {
                    if (error is not OperationCanceledException)
                    {
                        Log($"エラー {(IsOperationalError(error) ? error.Message : error.ToString())}");
                    }
                }

                return token.IsCancellationRequested ? 130 : 1;
            }
            finally
            {
                progress.Finish(token.IsCancellationRequested || !processing.IsCompletedSuccessfully);
            }

            token.ThrowIfCancellationRequested();
            return progress.Failed == 0 ? 0 : 1;

            async ValueTask ProcessVideoAsync(int index, CancellationToken workerToken)
            {
                workerToken.ThrowIfCancellationRequested();
                var job = videos[index];
                progress.Start(index);
                bool exists;
                try
                {
                    exists = InputFinder.OutputExists(job, overwrite);
                }
                catch (Exception error) when (IsOperationalError(error))
                {
                    progress.Complete(index, JobStatus.Failed, $"{job.Destination} | {error.Message}");
                    return;
                }

                if (exists && !overwrite)
                {
                    progress.Complete(index, JobStatus.Skipped, $"出力がすでにあります。 {job.Destination}");
                    return;
                }

                // ツールの検索失敗はバッチ全体を停止する。
                workerToken.ThrowIfCancellationRequested();
                var (ffmpeg, ffprobe) = tools.Value;
                bool success;
                try
                {
                    progress.Report(index, "動画情報を取得");
                    var video = await VideoProbe.ReadAsync(ffprobe, job.Source, workerToken);
                    progress.Report(index, "コンタクトシートを生成");
                    success = await ContactSheet.GenerateAsync(ffmpeg, job, video, options, overwrite,
                        progress.Log, workerToken);
                }
                catch (Exception error) when (IsOperationalError(error))
                {
                    progress.Complete(index, JobStatus.Failed, $"{job.Source} | {error.Message}");
                    return;
                }

                if (success)
                {
                    progress.Complete(index, JobStatus.Succeeded);
                }
                else
                {
                    progress.Complete(index, JobStatus.Skipped, $"別の処理が先に出力を確定しました。 {job.Destination}");
                }
            }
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

    internal static int ResolveJobs(int? jobs, int? configured, int processors) => (jobs ?? configured) switch
    {
        null => Math.Clamp(processors / 4, 1, 4),
        int value and >= 1 and <= 8 => value,
        _ => throw new ArgumentException("--jobsには1～8の整数を指定してください。"),
    };

    internal static Task RunBatchAsync(int count, int limit, Func<int, CancellationToken, ValueTask> process,
        CancellationToken token) =>
        Parallel.ForEachAsync(Enumerable.Range(0, count), new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Min(count, limit),
            CancellationToken = token,
        }, process);
}
