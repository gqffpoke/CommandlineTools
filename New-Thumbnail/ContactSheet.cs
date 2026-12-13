using System.Globalization;
using System.Text;
using New_Thumbnail.Infrastructure;
using static New_Thumbnail.Infrastructure.ConsoleOutput;

namespace New_Thumbnail;

/// <summary>コンタクトシートの格子、余白、出力幅とJPEG XLの画質を指定します。</summary>
/// <param name="Columns">コマの列数です。</param>
/// <param name="Rows">コマの行数です。</param>
/// <param name="Margin">外周の余白をピクセルで表した値です。</param>
/// <param name="Gap">コマ間の余白をピクセルで表した値です。</param>
/// <param name="Width">余白を含む出力幅をピクセルで表した値です。</param>
/// <param name="Distance">libjxlの画質を0から15の距離で指定します。0は可逆で、正の値は小さいほど高画質です。</param>
internal readonly record struct SheetOptions(int Columns, int Rows, int Margin, int Gap, int Width, double Distance)
{
    /// <summary>外周と間隔を差し引いた、すべての列のコマの幅の合計です。</summary>
    internal long FrameWidthTotal => Width - 2L * Margin - (Columns - 1L) * Gap;

    /// <summary>コマ数、幅、余白、画質を動画処理に入る前に検証します。</summary>
    /// <exception cref="ArgumentException">指定値が範囲外か、幅にコマが収まりません。</exception>
    internal void Validate()
    {
        if (Columns < 1 || Rows < 1 || (long)Columns * Rows > 64)
        {
            throw new ArgumentException("--columnsと--rowsは1以上とし、コマ数は64以下にしてください。");
        }

        if (Margin < 0 || Gap < 0)
        {
            throw new ArgumentException("--marginと--gapは0以上にしてください。");
        }

        if (Width > 8192 || FrameWidthTotal < 3L * Columns)
        {
            throw new ArgumentException("--widthは8192以下とし、余白と間隔を引いた後も各列に3ピクセル以上を確保してください。");
        }

        if (!double.IsFinite(Distance) || Distance is < 0 or > 15)
        {
            throw new ArgumentException("--distanceには0から15までの数値を指定してください。");
        }
    }
}

/// <summary>動画の複数の場面からコンタクトシートを生成し、JPEG XLとして確定します。</summary>
internal static class ContactSheet
{
    private const int ErrorFileExists = unchecked((int)0x80070050);
    private const int ErrorAlreadyExists = unchecked((int)0x800700B7);

    /// <summary>各シーク位置のキーフレームを1回のFFmpeg実行で合成し、生成成功後に出力を確定します。</summary>
    /// <param name="ffmpeg">FFmpegの絶対パスです。</param>
    /// <param name="job">元動画と確定先です。</param>
    /// <param name="video">元動画の表示区間、ストリームと表示比です。</param>
    /// <param name="options">事前に検証したレイアウトと画質のオプションです。</param>
    /// <param name="overwrite">既存の出力を置き換える場合は <see langword="true" /> です。</param>
    /// <param name="warn">作業フォルダーの削除失敗を報告します。</param>
    /// <param name="token">処理を中断するトークンです。</param>
    /// <returns>出力を確定した場合は <see langword="true" />、既存出力を残した場合は <see langword="false" /> です。</returns>
    /// <remarks>一時出力は確定先と同じボリュームに置き、失敗や中断時も作業フォルダーを片付けます。</remarks>
    /// <exception cref="ArgumentException">明示出力がディレクトリ、または元動画と同一のファイルです。</exception>
    /// <exception cref="InvalidDataException">表示比と設定から求まる完成寸法が上限を超えます。</exception>
    /// <exception cref="IOException">出力を生成または確定できません。</exception>
    /// <exception cref="UnauthorizedAccessException">作業フォルダーの作成または出力の確定が許可されていません。</exception>
    /// <exception cref="OperationCanceledException">処理が中断されました。</exception>
    internal static async Task<bool> GenerateAsync(
        string ffmpeg, VideoJob job, VideoInfo video, SheetOptions options, bool overwrite, Action<string> warn, CancellationToken token)
    {
        var filters = BuildFilters(video, options);
        var destinationDirectory = Path.GetDirectoryName(job.Destination)!;
        var workspace = Path.Combine(destinationDirectory, $".new-thumbnail-{Guid.NewGuid():N}");
        var filterPath = Path.Combine(workspace, "filters.txt");
        var staged = Path.Combine(workspace, "sheet.jxl");
        var arguments = BuildArguments(job.Source, video, options, filterPath, staged);

        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(workspace);
        try
        {
            File.WriteAllText(filterPath, filters);
            await ProcessRunner.RunAsync(ffmpeg, Path.GetDirectoryName(job.Source)!, arguments, token);
            var image = new FileInfo(staged);
            if (!image.Exists || image.Length == 0)
            {
                throw new IOException("生成したJPEG XLが空か、見つかりません。");
            }

            token.ThrowIfCancellationRequested();
            if (InputFinder.OutputExists(job, overwrite) && !overwrite)
            {
                return false;
            }

            token.ThrowIfCancellationRequested();
            try
            {
                File.Move(staged, job.Destination, overwrite);
            }
            catch (IOException error) when (!overwrite && error.HResult is ErrorFileExists or ErrorAlreadyExists)
            {
                // 存在確認から確定までの間に別プロセスがファイルを作成した場合もスキップする。
                if (InputFinder.OutputExists(job, overwrite))
                {
                    return false;
                }

                throw;
            }

            return true;
        }
        finally
        {
            // 中断時もハンドルの解放を待って後始末を試みる。
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Directory.Delete(workspace, true);
                    break;
                }
                catch (DirectoryNotFoundException)
                {
                    break;
                }
                catch (Exception error) when (IsOperationalError(error))
                {
                    if (attempt == 2)
                    {
                        warn($"警告 作業フォルダーを削除できませんでした。 {workspace} | {error.Message}");
                        break;
                    }

                    await Task.Delay(attempt == 0 ? 100 : 300);
                }
            }
        }
    }

    private static string BuildFilters(VideoInfo video, SheetOptions options)
    {
        var averageContentWidth = (double)options.FrameWidthTotal / options.Columns - 2;
        var contentHeight = Math.Max(1,
            Math.Round(averageContentWidth / video.AspectRatio, MidpointRounding.AwayFromZero));
        var height = (contentHeight + 2) * options.Rows + 2L * options.Margin + (options.Rows - 1L) * options.Gap;
        if (height > 8192 || height * options.Width > 32 * 1024 * 1024)
        {
            throw new InvalidDataException("完成画像の高さが8192ピクセル、または総画素数が32 Miピクセルを超えます。");
        }

        var outputHeight = (int)height;
        var frameHeight = (int)contentHeight + 2;
        var baseFrameWidth = (int)(options.FrameWidthTotal / options.Columns);
        var extraPixels = options.FrameWidthTotal % options.Columns;
        var count = options.Columns * options.Rows;

        var graph = new StringBuilder();
        var labels = new StringBuilder();
        var positions = new List<string>(count);
        var index = 0;
        for (var row = 0; row < options.Rows; row++)
        {
            var y = (int)(row * (frameHeight + (long)options.Gap));
            var x = 0L;
            for (var column = 0; column < options.Columns; column++)
            {
                var frameWidth = baseFrameWidth + (column < extraPixels ? 1 : 0);
                graph.Append(CultureInfo.InvariantCulture,
                    $"[{index}:{video.StreamIndex}]trim=end_frame=1,setpts=PTS-STARTPTS,scale={frameWidth - 2}:{contentHeight}:flags=lanczos,setsar=1,format=rgb24,pad={frameWidth}:{frameHeight}:1:1:black[t{index}];");
                labels.Append(CultureInfo.InvariantCulture, $"[t{index}]");
                positions.Add(FormattableString.Invariant($"{x}_{y}"));
                x += frameWidth + (long)options.Gap;
                index++;
            }
        }

        if (count > 1)
        {
            graph.Append(CultureInfo.InvariantCulture,
                $"{labels}xstack=inputs={count}:layout={string.Join('|', positions)}:fill=white[grid];");
        }

        graph.Append(count > 1 ? "[grid]" : "[t0]");
        graph.Append(CultureInfo.InvariantCulture,
            $"pad={options.Width}:{outputHeight}:{options.Margin}:{options.Margin}:white[out]");
        return graph.ToString();
    }

    private static List<string> BuildArguments(
        string source, VideoInfo video, SheetOptions options, string filterPath, string staged)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-nostdin", "-nostats", "-loglevel", "error", "-xerror", "-abort_on", "empty_output",
        };
        var count = options.Columns * options.Rows;
        var relativeSource = @".\" + Path.GetFileName(source);
        for (var index = 0; index < count; index++)
        {
            var time = video.Start + video.Duration * ((index + 0.5) / count);
            arguments.AddRange(
            [
                "-ss", time.ToString("F6", CultureInfo.InvariantCulture), "-noaccurate_seek", "-skip_frame:v", "nokey",
                "-threads:v", "1", "-an", "-sn", "-dn", "-i", relativeSource,
            ]);
        }

        // FFmpegが引数をfloatへ変換しても、ごく小さい正の値を可逆の0と区別する。
        var distance = options.Distance is > 0 and < 0.01 ? 0.01 : options.Distance;
        arguments.AddRange(
        [
            "-/filter_complex", filterPath, "-map", "[out]", "-frames:v", "1", "-c:v", "libjxl", "-pix_fmt", "rgb24",
            "-distance", distance.ToString("G", CultureInfo.InvariantCulture), "-effort", "9",
            "-n", "-f", "image2", "-update", "1", staged,
        ]);
        return arguments;
    }
}
