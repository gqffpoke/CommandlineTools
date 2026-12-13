using Convert_ArchiveToCb7.Infrastructure;
using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;
using static Convert_ArchiveToCb7.Infrastructure.ProcessRunner;
using static Convert_ArchiveToCb7.Infrastructure.WindowsFileSystem;

namespace Convert_ArchiveToCb7.Images;

/// <summary>利用中の <c>cjxl.exe</c> が扱える入力形式を調べ、画像ごとに元画像とJPEG XL候補を比較します。</summary>
internal sealed class ImageConverter
{
    private const string LosslessJpegOption = "--lossless_jpeg=1";
    private const string JpegReconstructionError = "JPEG bitstream reconstruction data could not be created.";

    private readonly string cjxl;
    private readonly int jobs;
    private readonly bool verbose;
    private readonly bool retryWithoutJpegReconstruction;

    internal ImagePlanner Planner { get; }

    /// <summary><c>PATH</c> から <c>cjxl.exe</c> を探し、変換に使える入力形式を読み取ります。</summary>
    /// <param name="jobs">同時に変換できる画像の上限です。1以上を指定します。</param>
    /// <param name="verbose">画像ごとの変換結果や候補の比較を標準エラーに書き込む場合は <see langword="true"/> です。</param>
    /// <param name="retryWithoutJpegReconstruction">JPEGのビット列復元データを作れないときに、そのデータを省いて再試行する場合は <see langword="true"/> です。</param>
    /// <param name="token">入力形式の照会を中断するためのトークンです。</param>
    /// <exception cref="FileNotFoundException"><c>PATH</c> に <c>cjxl.exe</c> が見つかりません。</exception>
    /// <exception cref="IOException"><c>cjxl.exe</c> のヘルプを読み取れないか、JPEGとJPEG XLの両方を入力として扱えません。</exception>
    /// <exception cref="System.ComponentModel.Win32Exception"><c>cjxl.exe</c> を起動できませんでした。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によって照会が中断されました。</exception>
    internal ImageConverter(int jobs, bool verbose, bool retryWithoutJpegReconstruction, CancellationToken token)
    {
        cjxl = FindCjxl();
        Planner = ImagePlanner.FromHelp(RunTool(cjxl, Environment.CurrentDirectory, token, "--help"));
        this.jobs = jobs;
        this.verbose = verbose;
        this.retryWithoutJpegReconstruction = retryWithoutJpegReconstruction;
    }


    /// <summary>圧縮対象のツリーに収録する画像1枚の変換結果を表します。</summary>
    /// <param name="Path">採用した画像の相対パスです。元画像を採用した場合は入力の相対パスになります。</param>
    /// <param name="Size">採用した画像のバイト数です。</param>
    /// <param name="Selection">各候補のサイズと、収録する画像を示す診断メッセージです。</param>
    internal sealed record ImageResult(string Path, long Size, string Selection);

    /// <summary><c>PATH</c> の先頭から <c>cjxl.exe</c> を探します。</summary>
    /// <returns>最初に見つかった実行ファイルの絶対パスです。その後の呼び出しで作業フォルダーを変更しても同じ実行ファイルを使えます。</returns>
    /// <exception cref="FileNotFoundException"><c>PATH</c> に <c>cjxl.exe</c> が見つかりません。</exception>
    private static string FindCjxl()
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var folder in folders)
        {
            var candidate = Path.Combine(folder.Trim('"'), "cjxl.exe");
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }
        throw new FileNotFoundException("PATHにcjxl.exeが見つかりません。");
    }

    /// <summary>画像を並列に変換し、採用した候補の配置を呼び出し側に委ねます。</summary>
    /// <param name="sourceRoot">読み取り専用として扱う入力ルートです。</param>
    /// <param name="workspace">変換候補の一時ファイルを書き込むフォルダーです。</param>
    /// <param name="images">出力先の衝突を確認した画像計画です。</param>
    /// <param name="placeImage">各ワーカーで呼び出します。元画像を採用した場合は第2引数がnull、それ以外は移動可能な一時ファイルのパスです。</param>
    /// <param name="reportProgress">開始時と画像の完了ごとに、完了枚数と全体の枚数を直列に受け取るコールバックです。</param>
    /// <param name="token">画像変換を中断するためのトークンです。</param>
    /// <returns>計画と同じ順序の変換結果です。画像計画が空なら空の配列を返します。</returns>
    /// <exception cref="IOException">画像変換または作業ツリーのファイル操作に失敗しました。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によって画像変換が中断されました。</exception>
    internal async Task<ImageResult[]> ConvertImagesAsync(
        string sourceRoot, string workspace, IReadOnlyList<ImageJob> images, Action<ImageJob, string?> placeImage,
        Action<int, int> reportProgress, CancellationToken token)
    {
        if (images.Count == 0)
        {
            Log("変換対象の画像はありません。");
            return [];
        }
        var parallelism = Math.Min(jobs, images.Count);
        var workers = Math.Max(0, Environment.ProcessorCount / parallelism - 1);
        var results = new ImageResult[images.Count];
        var progressLock = new object();
        var completed = 0;
        Log($"画像変換を開始 ({images.Count:N0} 枚、最大 {parallelism} 並列)。");
        reportProgress(completed, images.Count);

        await Parallel.ForEachAsync(Enumerable.Range(0, images.Count), new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = parallelism,
        }, async (index, workerToken) =>
        {
            var image = images[index];
            ImageResult result;
            try
            {
                result = await ConvertImageAsync(Path.Combine(sourceRoot, image.Source), workspace, image,
                    index, workers, placeImage, workerToken);
            }
            catch (Exception error) when (IsOperationalError(error))
            {
                throw new IOException($"画像の変換に失敗しました。 {image.Source} | {error.Message}", error);
            }
            results[index] = result;

            lock (progressLock)
            {
                completed++;
                if (verbose)
                {
                    Log($"画像選択 ({result.Selection}) {image.Source} → {result.Path}");
                }
                reportProgress(completed, images.Count);
            }
        });
        return results;
    }

    /// <summary>同サイズなら元画像、可逆、非可逆の順に優先し、配置後に不要な候補を削除します。</summary>
    private async Task<ImageResult> ConvertImageAsync(
        string input, string workspace, ImageJob image, int index, int workers,
        Action<ImageJob, string?> placeImage, CancellationToken token)
    {
        var losslessPath = Path.Combine(workspace, $"encoded-{index}.jxl");
        var losslessOption = image.Mode == ImageMode.LosslessJpeg ? LosslessJpegOption : "--distance=0";
        var originalSize = new FileInfo(input).Length;
        var losslessSize = await EncodeImageAsync(input, losslessPath, losslessOption, workers, token);

        // 同サイズなら先に並ぶ元画像、次いで可逆変換を優先する。
        var candidates = new List<(string Path, long Size, string Name)>(3)
        {
            (input, originalSize, "元画像"),
            (losslessPath, losslessSize, losslessOption[2..]),
        };
        if (image.Mode == ImageMode.Smallest)
        {
            // 同じ並列枠の中で、可逆変換に続けて非可逆の候補を生成する。
            var lossyPath = Path.Combine(workspace, $"encoded-{index}-d1.jxl");
            var lossySize = await EncodeImageAsync(input, lossyPath, "--distance=1", workers, token);
            candidates.Add((lossyPath, lossySize, "distance=1"));
        }

        var selected = SelectSmallest(candidates);
        var keptOriginal = selected.Path == input;
        placeImage(image, keptOriginal ? null : selected.Path);
        foreach (var candidate in candidates)
        {
            if (candidate.Path != input && candidate.Path != selected.Path)
            {
                TryCleanup(candidate.Path, () => File.Delete(candidate.Path));
            }
        }

        var sizes = string.Join("、", candidates.Select(candidate => $"{candidate.Name} {candidate.Size:N0} B"));
        var selection = $"{selected.Name}を採用。{sizes}";
        return new ImageResult(keptOriginal ? image.Source : image.Destination, selected.Size, selection);
    }

    internal static (string Path, long Size, string Name) SelectSmallest(
        List<(string Path, long Size, string Name)> candidates) => candidates.MinBy(candidate => candidate.Size);

    /// <summary>指定された変換オプションを使って、1枚分のJPEG XL候補を生成します。</summary>
    /// <param name="input">変換する画像の絶対パスです。</param>
    /// <param name="output">候補ファイルの絶対パスです。親フォルダーを外部ツールの作業フォルダーとして使います。</param>
    /// <param name="option">距離またはJPEG可逆変換を指定する <c>cjxl</c> の引数です。</param>
    /// <param name="workers"><c>cjxl</c> に渡す追加のワーカースレッド数です。</param>
    /// <param name="token">候補の生成を中断するためのトークンです。</param>
    /// <returns>生成した空でないJPEG XLファイルのバイト数です。</returns>
    /// <remarks>再試行が有効で、JPEGのビット列復元データの生成だけが失敗した場合は、途中の出力を消して復元データを省いて一度だけ再実行します。</remarks>
    /// <exception cref="IOException">変換ツールが失敗したか、空でない出力ファイルを確認できません。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によって生成が中断されました。</exception>
    private async Task<long> EncodeImageAsync(
        string input, string output, string option, int workers, CancellationToken token)
    {
        var workspace = Path.GetDirectoryName(output) ?? throw new IOException("画像の作業フォルダーがありません。");
        string[] arguments = [input, output, "--effort=9", option, $"--num_threads={workers}", "--quiet"];
        try
        {
            await RunToolAsync(cjxl, workspace, token, arguments);
        }
        catch (ToolExitException error) when (retryWithoutJpegReconstruction && option == LosslessJpegOption &&
            (error.StandardError.Contains(JpegReconstructionError, StringComparison.Ordinal) ||
             error.StandardOutput.Contains(JpegReconstructionError, StringComparison.Ordinal)))
        {
            token.ThrowIfCancellationRequested();
            File.Delete(output);
            Log($"警告 JPEGの復元データを省いて再試行します。 {Path.GetFileName(input)}");
            await RunToolAsync(cjxl, workspace, token, [.. arguments, "--allow_jpeg_reconstruction", "0"]);
        }

        token.ThrowIfCancellationRequested();
        var encoded = new FileInfo(output);
        if (!encoded.Exists || encoded.Length == 0)
        {
            throw new IOException($"変換済みのJPEG XLがありません。 {option}");
        }
        return encoded.Length;
    }
}
