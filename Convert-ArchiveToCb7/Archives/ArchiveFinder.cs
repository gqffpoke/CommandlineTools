using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;
using static Convert_ArchiveToCb7.Infrastructure.WindowsFileSystem;

namespace Convert_ArchiveToCb7.Archives;

/// <summary>入力アーカイブ1件と、同じフォルダーに作成するCB7の出力先を表します。</summary>
/// <param name="Source">入力アーカイブの絶対パスです。</param>
/// <param name="Destination">CB7の絶対パスです。入力がCB7の場合は元のパスを置き換えます。</param>
/// <param name="Types">7-Zipの一覧で許容するアーカイブ形式名です。</param>
internal sealed record ArchiveJob(string Source, string Destination, string[] Types);

/// <summary>指定されたファイルやフォルダーから変換対象と出力先を確定します。</summary>
internal static class ArchiveFinder
{
    private static readonly string[] RarTypes = ["Rar", "Rar5"];

    private static readonly Dictionary<string, string[]> ArchiveTypes = new(WindowsNames)
    {
        [".zip"] = ["zip"],
        [".cbz"] = ["zip"],
        [".7z"] = ["7z"],
        [".rar"] = RarTypes,
        [".cbr"] = RarTypes,
        [".cb7"] = ["7z"],
    };

    /// <summary>指定順に入力を調べ、各アーカイブの出力先を割り当てます。</summary>
    /// <param name="paths">既存のファイルまたはフォルダーのパスです。相対パスは現在のディレクトリを基準に解決します。</param>
    /// <param name="includeCb7">フォルダーの再帰検索で見つかったCB7を対象に含める場合は <see langword="true"/> です。</param>
    /// <param name="token">入力の列挙を中断するためのトークンです。</param>
    /// <returns>重複した入力を除いた変換対象です。対象がなければ空のリストを返します。</returns>
    /// <remarks>フォルダー内は再解析ポイントをたどらずに再帰検索します。直接指定されたCB7は常に対象に含めます。</remarks>
    /// <exception cref="ArgumentException">パスが無効か、直接指定したファイルの拡張子が対象外です。</exception>
    /// <exception cref="IOException">入力にアクセスできないか、直接指定した入力が再解析ポイントか、異なる入力の出力先が衝突しています。</exception>
    /// <exception cref="UnauthorizedAccessException">入力の属性の読み取りまたはフォルダーの列挙が許可されていません。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> によって列挙が中断されました。</exception>
    internal static List<ArchiveJob> Find(IEnumerable<string> paths, bool includeCb7, CancellationToken token)
    {
        var sources = new HashSet<string>(WindowsNames);
        var destinations = new HashSet<string>(WindowsNames);
        var jobs = new List<ArchiveJob>();
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            var fullPath = Path.GetFullPath(path);
            var attributes = File.GetAttributes(fullPath);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"通常のアーカイブファイルまたはフォルダーを指定してください。 {fullPath}");

            IEnumerable<string> candidates = [fullPath];
            var fromDirectory = attributes.HasFlag(FileAttributes.Directory);
            if (fromDirectory)
            {
                Log($"アーカイブを再帰検索 {fullPath}");
                candidates = Directory.EnumerateFiles(fullPath, "*", RecursiveFiles)
                    .Where(file => ArchiveTypes.ContainsKey(Path.GetExtension(file)))
                    .Order(WindowsNames);
            }

            foreach (var file in candidates)
            {
                token.ThrowIfCancellationRequested();
                var extension = Path.GetExtension(file);
                if (fromDirectory && !includeCb7 && WindowsNames.Equals(extension, ".cb7"))
                {
                    Log($"スキップ フォルダー検索で見つかったCB7です（対象に含めるには --include-cb7）。 {file}");
                    continue;
                }
                if (!ArchiveTypes.TryGetValue(extension, out var types))
                    throw new ArgumentException($"ZIP、CBZ、7z、RAR、CBR、CB7形式のファイルを指定してください。 {file}");
                if (!sources.Add(file))
                    continue;

                var output = Path.ChangeExtension(file, ".cb7");
                if (!destinations.Add(output))
                    throw new IOException($"入力間でCB7の出力先が衝突しています。 {output}");
                jobs.Add(new ArchiveJob(file, output, types));
            }
        }
        return jobs;
    }
}
