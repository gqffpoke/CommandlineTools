using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Convert_ArchiveToCb7.Images;
using Convert_ArchiveToCb7.Infrastructure;
using static Convert_ArchiveToCb7.Archives.ArchiveManifest;
using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;
using static Convert_ArchiveToCb7.Infrastructure.ProcessRunner;
using static Convert_ArchiveToCb7.Infrastructure.WindowsFileSystem;

namespace Convert_ArchiveToCb7.Archives;

/// <summary>アーカイブを展開し、画像を変換して検証済みのCB7を確定します。</summary>
/// <param name="sevenZip">利用可能な <c>7z.exe</c> の絶対パスです。</param>
/// <param name="imageConverter">入力画像の変換方針と並列数を設定した画像変換器です。</param>
/// <param name="verbose">作業フォルダーのパスを標準エラーに記録する場合は <see langword="true" /> です。</param>
/// <param name="keepSource">CB7以外の元アーカイブをゴミ箱へ移さずに保持する場合は <see langword="true" /> です。</param>
internal sealed class ArchiveConverter(string sevenZip, ImageConverter imageConverter, bool verbose, bool keepSource)
{
    private readonly Cb7Writer writer = new(sevenZip);
    internal Action<string> Recycle { get; init; } = RecycleBin.Send;

    /// <summary>アーカイブ1件を変換し、整合性と収録内容を確認したCB7を指定されたパスに確定します。</summary>
    /// <param name="job">入力、出力先、許容する入力形式を指定した変換計画です。</param>
    /// <param name="progress">処理中の工程と画像の完了枚数の表示先です。</param>
    /// <param name="token">展開、画像変換、再圧縮および検証を中断するためのトークンです。</param>
    /// <remarks>
    ///     WindowsのSTAスレッドから呼び出します。出力先単位で排他制御し、検証後に既存の出力をゴミ箱へ移します。
    ///     CB7以外の元アーカイブは、保持する設定の場合に元の場所に残します。
    ///     入力がCB7の場合は、保持する設定でも元のCB7をゴミ箱へ移します。入力と出力が同じ場合は、移動後に出力を確定します。
    ///     出力先の親フォルダーが存在しない場合は、再圧縮の直前に作成します。
    ///     確定時のエラーによっては、検証済みのCB7が出力先または診断に表示した仮ファイルに残ります。
    /// </remarks>
    /// <exception cref="IOException">分割RARを指定したか、外部ツールの実行、画像の変換、排他制御、ファイル操作、またはゴミ箱への移動に失敗しました。</exception>
    /// <exception cref="InvalidDataException">入力の収録内容を処理できないか、展開または再圧縮の検証に失敗しました。</exception>
    /// <exception cref="UnauthorizedAccessException">入力、出力先、作業フォルダーへのアクセスが許可されていません。</exception>
    /// <exception cref="System.Runtime.InteropServices.COMException">既存の出力をゴミ箱へ移す際にWindows Shellの呼び出しが失敗しました。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token" /> によって変換が中断されました。</exception>
    internal void ConvertArchive(
        ArchiveJob job, ArchiveProgress progress, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        if (Regex.IsMatch(job.Source, @"\.part\d+\.(?:rar|cbr)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            throw new IOException($"分割RARは処理できません。 {job.Source}");
        }

        if (Directory.Exists(job.Destination))
        {
            throw new IOException($"出力先に同名のフォルダーがあります。 {job.Destination}");
        }

        var workspace = new ConversionWorkspace(job.Destination);

        // PowerShell版と同じミューテックス名で、両版からの同時更新を防ぐ。
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(job.Destination.ToUpperInvariant())));
        using var mutex = new Mutex(false, $@"Local\Convert-ArchiveToCb7-{key}");
        if (!Acquire(mutex))
        {
            throw new IOException($"別の処理が同じ出力先を使用しています。 {job.Destination}");
        }

        try
        {
            using (workspace)
            {
                ConvertLocked(job, workspace, progress, elapsed, token);
            }
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private void ConvertLocked(ArchiveJob job, ConversionWorkspace workspace, ArchiveProgress progress,
        Stopwatch elapsed, CancellationToken token)
    {
        var replacingInput = WindowsNames.Equals(job.Source, job.Destination);
        long sourceLength;
        DateTime sourceTime;
        using (var input = File.Open(job.Source, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            sourceLength = input.Length;
            sourceTime = File.GetLastWriteTimeUtc(job.Source);
            var entries = ExtractAndConvert(job, workspace, progress, token);
            writer.WriteAndVerify(workspace, entries, progress, token);

            // 別パスの出力は元入力をロックしている間に確定する。
            if (!replacingInput)
            {
                progress.ReportStage("CB7を確定中");
                ArchivePublisher.Publish(workspace.StagedArchive, job.Destination, Recycle);
            }
        }

        if (!keepSource || WindowsNames.Equals(Path.GetExtension(job.Source), ".cb7"))
        {
            RetireSource(job, sourceLength, sourceTime, replacingInput, progress);
        }

        if (replacingInput)
        {
            ArchivePublisher.PublishAfterSourceRemoval(workspace, job.Destination);
        }

        const double bytesPerMegabyte = 1_000_000;
        var resultLength = new FileInfo(job.Destination).Length;
        var delta = resultLength - sourceLength;
        Log($"完了 ({elapsed.Elapsed.TotalSeconds:F1} 秒) {job.Destination}");
        Log($"圧縮ファイルサイズ {sourceLength / bytesPerMegabyte:N3} MB → {resultLength / bytesPerMegabyte:N3} MB " +
            $"({delta / bytesPerMegabyte:+#,0.000;-#,0.000;0.000} MB、{(double)delta / sourceLength:+0.00%;-0.00%;0.00%})");
    }

    private Dictionary<string, long> ExtractAndConvert(ArchiveJob job, ConversionWorkspace workspace,
        ArchiveProgress progress, CancellationToken token)
    {
        var tree = workspace.Tree;
        progress.ReportStage("収録内容を確認中");
        var entries = ReadManifest(sevenZip, job.Source, job.Types, token);
        var images = imageConverter.Planner.Plan(entries);
        Directory.CreateDirectory(tree);
        progress.ReportStage($"展開中 ({entries.Count:N0} 項目)");
        if (verbose)
        {
            Log($"作業フォルダー {workspace.Root}");
        }

        RunTool(sevenZip, workspace.Root, token, "x", "-sccUTF-8", "-bsp0", "-bso0", "-p-", "-y",
            $"-o{tree}", "--", job.Source);
        AssertSameManifest(entries, ReadTree(tree, token), "展開結果");

        var results = imageConverter.ConvertImagesAsync(tree, workspace.Root, images, PlaceImage,
            progress.ReportImages, token).GetAwaiter().GetResult();
        for (var i = 0; i < results.Length; i++)
        {
            var result = results[i];
            if (images[i].Source != result.Path)
            {
                entries.Remove(images[i].Source);
            }

            entries[result.Path] = result.Size;
        }

        return entries;

        // ワーカーごとに展開済みの画像だけを置換し、ツリー全体のコピーを避ける。
        void PlaceImage(ImageJob image, string? encoded)
        {
            if (encoded is not null)
            {
                ReplaceImage(Path.Combine(tree, image.Source), Path.Combine(tree, image.Destination), encoded);
            }
        }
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
        {
            original.IsReadOnly = false;
        }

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

    private void RetireSource(ArchiveJob job, long sourceLength, DateTime sourceTime, bool replacingInput,
        ArchiveProgress progress)
    {
        var original = new FileInfo(job.Source);
        if (!original.Exists || original.Length != sourceLength || original.LastWriteTimeUtc != sourceTime ||
            original.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            var status = replacingInput ? "置換を中断しました。" : "CB7は作成されました。ゴミ箱への移動を中断しました。";
            throw new IOException($"元アーカイブが変わりました。{status} {job.Source}");
        }

        progress.ReportStage("元アーカイブをゴミ箱へ移動中");
        try
        {
            Recycle(job.Source);
        }
        catch (Exception error) when (IsOperationalError(error))
        {
            var status = replacingInput ? "置換を中断しました。" : "CB7は作成されました。";
            throw new IOException($"元ファイルをゴミ箱へ移せませんでした。{status} {job.Destination} | {error.Message}", error);
        }
    }

    /// <summary>別の処理による解放を待たずに、出力先のミューテックスの所有権を取得します。</summary>
    /// <param name="mutex">出力先に対応するミューテックスです。</param>
    /// <returns>所有権を取得できた場合は <see langword="true" /> です。前の所有者が解放せずに終了した場合の取得も含みます。</returns>
    /// <remarks>取得に成功した呼び出し元が、同じスレッドで所有権を解放します。</remarks>
    private static bool Acquire(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }
}
