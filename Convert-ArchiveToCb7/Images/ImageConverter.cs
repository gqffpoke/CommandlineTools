using System.Text.RegularExpressions;
using Convert_ArchiveToCb7.Infrastructure;
using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;
using static Convert_ArchiveToCb7.Infrastructure.ProcessRunner;
using static Convert_ArchiveToCb7.Infrastructure.WindowsFileSystem;

namespace Convert_ArchiveToCb7.Images;

/// <summary>利用中の <c>cjxl.exe</c> が扱える入力形式を調べ、作業フォルダー内の画像をJPEG XLに変換します。</summary>
internal sealed class ImageConverter
{
    private const string LosslessJpegOption = "--lossless_jpeg=1";
    private const string JpegReconstructionError = "JPEG bitstream reconstruction data could not be created.";

    private static readonly (string Format, string[] Extensions)[] ImageFormats =
    [
        ("JXL", [".jxl"]),
        ("JPEG", [".jpg", ".jpeg", ".jpe", ".jfif"]),
        ("PNG", [".png"]),
        ("APNG", [".apng"]),
        ("GIF", [".gif"]),
        ("EXR", [".exr"]),
        ("PPM", [".ppm", ".pgm"]),
        ("PNM", [".pnm"]),
        ("PFM", [".pfm"]),
        ("PAM", [".pam"]),
        ("PGX", [".pgx"]),
        ("PSD", [".psd"]),
    ];

    private static readonly HashSet<string> ImageExtensions = new(
        ImageFormats.SelectMany(format => format.Extensions).Concat(
            [".bmp", ".webp", ".avif", ".tif", ".tiff", ".heic", ".heif", ".ico", ".jp2", ".j2k", ".svg"]),
        WindowsNames);

    private readonly string cjxl;
    private readonly Dictionary<string, ImageMode> imageModes;
    private readonly int jobs;
    private readonly bool verbose;
    private readonly bool retryWithoutJpegReconstruction;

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
        imageModes = ReadImageModes(cjxl, token);
        this.jobs = jobs;
        this.verbose = verbose;
        this.retryWithoutJpegReconstruction = retryWithoutJpegReconstruction;
    }

    /// <summary>入力の画像形式に応じた変換と採用の方針を表します。</summary>
    internal enum ImageMode
    {
        /// <summary>既存のJPEG XLと <c>--distance=0</c> での再エンコード結果を比較します。</summary>
        ReencodeJxl,

        /// <summary>元のJPEGと <c>--lossless_jpeg=1</c> での可逆変換結果を比較します。</summary>
        LosslessJpeg,

        /// <summary>元画像と <c>--distance=0</c> および <c>--distance=1</c> の出力から最小サイズの候補を採用します。</summary>
        Smallest,
    }

    /// <summary>展開先の画像1枚に対する変換計画を表します。</summary>
    /// <param name="Source">展開先ルートを基準とする元画像の相対パスです。</param>
    /// <param name="Destination">JPEG XLを採用した場合の、展開先ルートを基準とする相対パスです。</param>
    /// <param name="Mode">画像の変換と候補の選び方です。</param>
    internal sealed record ImageJob(string Source, string Destination, ImageMode Mode);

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
                return Path.GetFullPath(candidate);
        }
        throw new FileNotFoundException("PATHにcjxl.exeが見つかりません。");
    }

    /// <summary><c>cjxl --help</c> が列挙する入力形式を、ファイル拡張子と変換方針に対応付けます。</summary>
    /// <param name="cjxl">利用する <c>cjxl.exe</c> の絶対パスです。</param>
    /// <param name="token">ヘルプの取得を中断するためのトークンです。</param>
    /// <returns>大文字小文字を区別しない拡張子と変換方針の対応です。JPEGとJPEG XLの拡張子を含みます。</returns>
    /// <exception cref="IOException">ヘルプから入力形式を判定できないか、必須の入力形式に対応していません。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によってヘルプの取得が中断されました。</exception>
    private static Dictionary<string, ImageMode> ReadImageModes(string cjxl, CancellationToken token)
    {
        var help = RunTool(cjxl, Environment.CurrentDirectory, token, "--help");
        return ParseImageModes(help);
    }

    internal static Dictionary<string, ImageMode> ParseImageModes(string help)
    {
        const string prefix = "the input can be ";
        var line = help.Split('\n').Select(value => value.Trim()).FirstOrDefault(value => value.StartsWith(prefix, StringComparison.Ordinal));
        if (line is null)
            throw new IOException("cjxl --help から入力形式を判定できませんでした。");

        var modes = new Dictionary<string, ImageMode>(WindowsNames);
        foreach (var (format, extensions) in ImageFormats)
        {
            if (!Regex.IsMatch(line, $@"\b{format}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                continue;
            var mode = format switch
            {
                "JXL" => ImageMode.ReencodeJxl,
                "JPEG" => ImageMode.LosslessJpeg,
                _ => ImageMode.Smallest,
            };
            foreach (var extension in extensions)
                modes.Add(extension, mode);
        }
        if (!modes.ContainsKey(".jxl") || !modes.ContainsKey(".jpg"))
            throw new IOException("既存のJPEG XLとJPEGを入力として扱えるcjxlが必要です。");
        return modes;
    }

    /// <summary>展開前に変換対象を選び、JPEG XL候補の出力先を予約します。</summary>
    /// <param name="entries">相対パスとバイト数を対応付けた収録一覧です。フォルダーの値は <c>-1</c> です。</param>
    /// <returns>変換対象の計画です。利用可能な入力形式に該当するファイルがなければ空のリストを返します。</returns>
    /// <remarks>対応外の画像は変換計画から外し、既知の画像拡張子には元のまま収録する旨を出力します。</remarks>
    /// <exception cref="IOException">予定した変換先が既存項目または別の画像の変換先と衝突しています。</exception>
    internal List<ImageJob> PlanImages(Dictionary<string, long> entries) => PlanImages(entries, imageModes);

    internal static List<ImageJob> PlanImages(Dictionary<string, long> entries, Dictionary<string, ImageMode> modes)
    {
        var names = new HashSet<string>(entries.Keys, WindowsNames);
        var plan = new List<ImageJob>();
        foreach (var (path, size) in entries)
        {
            if (size < 0)
                continue;
            var extension = Path.GetExtension(path);
            if (!modes.TryGetValue(extension, out var mode))
            {
                if (ImageExtensions.Contains(extension))
                    Log($"警告 cjxlの対象外として元の画像を収録します。 {path}");
                continue;
            }
            var output = Path.ChangeExtension(path, ".jxl");
            if (!WindowsNames.Equals(path, output) && !names.Add(output))
                throw new IOException($"変換先のパスが衝突しています。 {output}");
            plan.Add(new ImageJob(path, output, mode));
        }
        return plan;
    }

    /// <summary>設定された並列数の範囲で画像を変換し、選んだ画像で作業ツリーを更新します。</summary>
    /// <param name="tree">展開先のルートフォルダーです。</param>
    /// <param name="workspace">変換候補の一時ファイルを書き込むフォルダーです。</param>
    /// <param name="images">出力先の衝突を確認した画像計画です。</param>
    /// <param name="reportProgress">開始時と画像の完了ごとに、完了枚数と全体の枚数を直列に受け取るコールバックです。</param>
    /// <param name="token">画像変換を中断するためのトークンです。</param>
    /// <returns>計画と同じ順序の変換結果です。画像計画が空なら空の配列を返します。</returns>
    /// <remarks>画像単位で置換するため、失敗や中断が起きるまでに変換済みの画像が作業ツリーに残ることがあります。</remarks>
    /// <exception cref="IOException">画像変換または作業ツリーのファイル操作に失敗しました。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によって画像変換が中断されました。</exception>
    internal async Task<ImageResult[]> ConvertImagesAsync(
        string tree, string workspace, List<ImageJob> images, Action<int, int> reportProgress, CancellationToken token)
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
                result = await ConvertImageAsync(tree, workspace, image, index, workers, workerToken);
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
                    Log($"画像選択 ({result.Selection}) {image.Source} → {result.Path}");
                reportProgress(completed, images.Count);
            }
        });
        return results;
    }

    /// <summary>画像1枚を変換し、元画像と変換結果のうち最小の候補を展開先に残します。</summary>
    /// <param name="tree">入力と採用後の画像を格納する展開先ルートです。</param>
    /// <param name="workspace">候補の一時ファイルを書き込むフォルダーです。</param>
    /// <param name="image">元画像、出力先、変換方針を指定した計画です。</param>
    /// <param name="index">一時ファイル名を他の画像と区別する、計画内で一意の位置です。</param>
    /// <param name="workers"><c>cjxl</c> に渡す追加のワーカースレッド数です。</param>
    /// <param name="token">変換を中断するためのトークンです。</param>
    /// <returns>収録する画像の相対パス、サイズ、各候補の比較結果です。</returns>
    /// <remarks>候補が同サイズの場合は元画像、可逆変換、非可逆変換の順で優先します。</remarks>
    /// <exception cref="IOException">JPEG XLの出力を生成できないか、展開先の画像を置き換えられません。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によって変換が中断されました。</exception>
    private async Task<ImageResult> ConvertImageAsync(
        string tree, string workspace, ImageJob image, int index, int workers, CancellationToken token)
    {
        var input = Path.Combine(tree, image.Source);
        var output = Path.Combine(tree, image.Destination);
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
        if (!keptOriginal)
            ReplaceImage(input, output, selected.Path);
        foreach (var candidate in candidates)
        {
            if (candidate.Path != input && candidate.Path != selected.Path)
                TryCleanup(candidate.Path, () => File.Delete(candidate.Path));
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
            throw new IOException($"変換済みのJPEG XLがありません。 {option}");
        return encoded.Length;
    }

    /// <summary>変換済みの一時ファイルで、展開先にある元画像を置き換えます。</summary>
    /// <param name="input">展開先にある元画像のパスです。</param>
    /// <param name="output">画像変換計画で予約した出力パスです。</param>
    /// <param name="temporaryImage">採用したJPEG XLの一時ファイルのパスです。</param>
    /// <remarks>元画像が読み取り専用なら属性を解除します。出力先の大文字小文字だけが異なる場合も計画の表記で置き換えます。</remarks>
    /// <exception cref="IOException">画像の移動または削除に失敗しました。</exception>
    /// <exception cref="UnauthorizedAccessException">画像の属性変更、移動、または削除が許可されていません。</exception>
    private static void ReplaceImage(string input, string output, string temporaryImage)
    {
        var original = new FileInfo(input);
        if (original.IsReadOnly)
            original.IsReadOnly = false;

        if (input == output)
        {
            File.Move(temporaryImage, output, overwrite: true);
        }
        else if (WindowsNames.Equals(input, output))
        {
            // 既存の大文字の .JXL も、アーカイブには .jxl として記録する。
            File.Delete(input);
            File.Move(temporaryImage, output);
        }
        else
        {
            File.Move(temporaryImage, output);
            File.Delete(input);
        }
    }
}
