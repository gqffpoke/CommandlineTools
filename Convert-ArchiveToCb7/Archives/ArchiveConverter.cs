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

        var destinationDirectory =
            Path.GetDirectoryName(job.Destination) ?? throw new IOException("出力先の親フォルダーを取得できません。");
        var temp = Path.GetFullPath(Environment.GetEnvironmentVariable("TEMP") ?? Path.GetTempPath());
        if (!Directory.Exists(temp))
        {
            throw new DirectoryNotFoundException($"一時フォルダーを確認してください。 {temp}");
        }

        var id = Guid.NewGuid().ToString("N");
        var workspace = Path.Combine(temp, $"cb7-work-{id}");
        var tree = Path.Combine(workspace, "tree");
        var staged = Path.Combine(destinationDirectory, $".cb7-part-{id}.tmp");
        var replacingInput = WindowsNames.Equals(job.Source, job.Destination);
        var keepStaged = false;

        // PowerShell版と同じミューテックス名で、両版からの同時更新を防ぐ。
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(job.Destination.ToUpperInvariant())));
        using var mutex = new Mutex(false, $@"Local\Convert-ArchiveToCb7-{key}");
        if (!Acquire(mutex))
        {
            throw new IOException($"別の処理が同じ出力先を使用しています。 {job.Destination}");
        }

        try
        {
            long sourceLength;
            DateTime sourceTime;
            using (var input = File.Open(job.Source, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                sourceLength = input.Length;
                sourceTime = File.GetLastWriteTimeUtc(job.Source);
                progress.ReportStage("収録内容を確認中");
                var entries = ReadManifest(sevenZip, job.Source, job.Types, token);
                var images = imageConverter.PlanImages(entries);
                Directory.CreateDirectory(tree);
                progress.ReportStage($"展開中 ({entries.Count:N0} 項目)");
                if (verbose)
                {
                    Log($"作業フォルダー {workspace}");
                }

                RunTool(sevenZip, workspace, token, "x", "-sccUTF-8", "-bsp0", "-bso0", "-p-", "-y",
                    $"-o{tree}", "--", job.Source);
                AssertSameManifest(entries, ReadTree(tree, token), "展開結果");

                var results = imageConverter.ConvertImagesAsync(tree, workspace, images, progress.ReportImages, token)
                    .GetAwaiter().GetResult();
                for (var i = 0; i < results.Length; i++)
                {
                    var result = results[i];
                    if (images[i].Source != result.Path)
                    {
                        entries.Remove(images[i].Source);
                    }

                    entries[result.Path] = result.Size;
                }

                progress.ReportStage($"CB7に再圧縮中 ({entries.Count:N0} 項目)");
                Directory.CreateDirectory(destinationDirectory);
                RunTool(sevenZip, tree, token, "a", "-t7z", "-mx=7", "-mtm=on", "-sccUTF-8", "-bsp0",
                    "-bso0", "--", staged, "*");
                progress.ReportStage("CB7の整合性と収録内容を検証中");
                RunTool(sevenZip, workspace, token, "t", "-sccUTF-8", "-bsp0", "-bso0", "--", staged);
                AssertSameManifest(entries, ReadManifest(sevenZip, staged, ["7z",], token), "再圧縮結果");
                token.ThrowIfCancellationRequested();

                if (!replacingInput)
                {
                    progress.ReportStage("CB7を確定中");
                    PublishArchive(staged, job.Destination);
                }
            }

            if (!keepSource || WindowsNames.Equals(Path.GetExtension(job.Source), ".cb7"))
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

            if (replacingInput)
            {
                // 元CB7は元のパスのままゴミ箱へ移し、その名前が空いてから新しいCB7を確定する。
                try
                {
                    File.Move(staged, job.Destination);
                }
                catch (Exception error) when (IsOperationalError(error))
                {
                    keepStaged = true;
                    throw new IOException(
                        $"置換先に確定できませんでした。元CB7はゴミ箱、新しいCB7は検証済みの仮ファイルにあります。 {staged} | {error.Message}",
                        error);
                }
            }

            const double bytesPerMegabyte = 1_000_000;
            var resultLength = new FileInfo(job.Destination).Length;
            var delta = resultLength - sourceLength;
            Log($"完了 ({elapsed.Elapsed.TotalSeconds:F1} 秒) {job.Destination}");
            Log($"圧縮ファイルサイズ {sourceLength / bytesPerMegabyte:N3} MB → {resultLength / bytesPerMegabyte:N3} MB " +
                $"({delta / bytesPerMegabyte:+#,0.000;-#,0.000;0.000} MB、{(double)delta / sourceLength:+0.00%;-0.00%;0.00%})");
        }
        finally
        {
            try
            {
                if (!keepStaged && Directory.Exists(destinationDirectory))
                {
                    TryCleanup(staged, () => File.Delete(staged));
                }

                TryCleanup(workspace, () => RemoveWorkspace(workspace, temp));
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
    }

    /// <summary>検証済みの仮ファイルを、入力と異なる最終パスへ移します。</summary>
    /// <param name="staged">整合性と収録内容を検証した仮ファイルのパスです。</param>
    /// <param name="destination">最終パスです。同名の出力があれば先にゴミ箱へ移します。</param>
    /// <exception cref="IOException">既存の出力が再解析ポイントか、ゴミ箱への移動を確認できないか、仮ファイルを確定できません。</exception>
    /// <exception cref="System.Runtime.InteropServices.COMException">既存の出力をゴミ箱へ移す際にWindows Shellの呼び出しが失敗しました。</exception>
    private void PublishArchive(string staged, string destination)
    {
        if (File.Exists(destination))
        {
            if (File.GetAttributes(destination).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"出力先を通常のファイルとして扱えません。 {destination}");
            }

            Log($"警告 既存の出力ファイルをゴミ箱へ移します。 {destination}");
            Recycle(destination);
        }

        File.Move(staged, destination);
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

    /// <summary>一時フォルダー直下に作成した作業フォルダーを再帰的に削除します。</summary>
    /// <param name="workspace">この変換で作成した作業フォルダーのパスです。</param>
    /// <param name="temp">作業フォルダーの親であることを確認するための一時フォルダーのパスです。</param>
    /// <remarks>作業フォルダーが存在しないか安全に特定できない場合は処理を終えます。読み取り専用ファイルが原因で削除を拒否された場合は、属性を解除して再試行します。</remarks>
    /// <exception cref="IOException">作業フォルダーの内容を列挙できないか、削除に失敗しました。</exception>
    /// <exception cref="UnauthorizedAccessException">属性の変更または作業フォルダーの削除が許可されていません。</exception>
    private static void RemoveWorkspace(string workspace, string temp)
    {
        var root = new DirectoryInfo(workspace);
        if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            !WindowsNames.Equals(root.Parent?.FullName, Path.TrimEndingDirectorySeparator(temp)))
        {
            return;
        }

        try
        {
            root.Delete(true);
        }
        catch (UnauthorizedAccessException)
        {
            foreach (var file in root.EnumerateFiles("*", RecursiveFiles))
            {
                if (file.IsReadOnly)
                {
                    file.IsReadOnly = false;
                }
            }

            root.Delete(true);
        }
    }
}
