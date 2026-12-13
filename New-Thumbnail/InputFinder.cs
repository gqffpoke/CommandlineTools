using New_Thumbnail.Infrastructure;

namespace New_Thumbnail;

/// <summary>対象動画1本と、そのJPEG XLの確定先を表します。</summary>
/// <param name="Source">動画の絶対パスです。</param>
/// <param name="Destination">生成結果の絶対パスです。</param>
/// <param name="HasExplicitOutput">出力先をコマンドラインで指定した場合は <see langword="true" /> です。</param>
internal sealed record VideoJob(string Source, string Destination, bool HasExplicitOutput);

/// <summary>入力パスを展開し、動画ごとの出力先を決定します。</summary>
internal static class InputFinder
{
    private static readonly StringComparer WindowsNames = StringComparer.OrdinalIgnoreCase;

    private static readonly HashSet<string> VideoExtensions = new(WindowsNames)
    {
        ".mkv", ".mp4", ".m4v", ".mov", ".avi", ".webm", ".wmv", ".mpg",
        ".mpeg", ".ts", ".m2ts", ".mts", ".flv", ".ogv", ".vob", ".3gp",
    };

    /// <summary>指定順に入力を調べ、重複を除いた処理対象と出力先を返します。</summary>
    /// <param name="paths">動画ファイル、または対象動画を検索するフォルダーです。</param>
    /// <param name="output">直接指定の動画1件に割り当てる出力パスです。</param>
    /// <param name="overwrite">明示出力への上書き時に元動画と同一か検査する場合は <see langword="true" /> です。</param>
    /// <param name="recursive">サブフォルダーも検索する場合は <see langword="true" /> です。</param>
    /// <param name="token">列挙を中断するトークンです。</param>
    /// <returns>処理対象の一覧です。対象動画がなければ空の一覧を返します。</returns>
    /// <exception cref="ArgumentException">入力または明示出力の指定に誤りがあります。</exception>
    /// <exception cref="IOException">ファイルシステムの状態を検査できません。</exception>
    /// <exception cref="UnauthorizedAccessException">属性の取得またはフォルダーの列挙が許可されていません。</exception>
    /// <exception cref="OperationCanceledException">入力の列挙が中断されました。</exception>
    internal static List<VideoJob> Find(
        string[] paths, string? output, bool overwrite, bool recursive, CancellationToken token)
    {
        if (paths.Length == 0)
        {
            throw new ArgumentException("入力パスを指定してください。使い方は --help で表示します。");
        }

        if (output is not null && paths.Length != 1)
        {
            throw new ArgumentException("--outputを使う場合は動画ファイルを1件だけ直接指定してください。");
        }

        var basePath = Environment.CurrentDirectory;
        var destination = output is null ? null : Path.GetFullPath(output, basePath);
        if (destination is not null)
        {
            var name = Path.GetFileName(destination);
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new ArgumentException($"--outputにはファイル名を含む出力パスを指定してください。 {destination}");
            }
        }

        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = recursive,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        var seen = new HashSet<string>(WindowsNames);
        var jobs = new List<VideoJob>();
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            var source = Path.GetFullPath(path, basePath);
            var attributes = ReadAttributes(source)
                             ?? throw new ArgumentException($"入力が見つかりません。 {source}");
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new ArgumentException($"再解析ポイントを含まない入力を指定してください。 {source}");
            }

            if (attributes.HasFlag(FileAttributes.Directory))
            {
                if (destination is not null)
                {
                    throw new ArgumentException("--outputを使う場合は動画ファイルを1件だけ直接指定してください。");
                }

                var candidates = new List<string>();
                foreach (var file in Directory.EnumerateFiles(source, "*", enumeration))
                {
                    token.ThrowIfCancellationRequested();
                    if (VideoExtensions.Contains(Path.GetExtension(file)))
                    {
                        candidates.Add(file);
                    }
                }

                candidates.Sort(WindowsNames);
                foreach (var file in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    if (seen.Add(file))
                    {
                        jobs.Add(new VideoJob(file, file + ".jxl", false));
                    }
                }

                continue;
            }

            if (!VideoExtensions.Contains(Path.GetExtension(source)))
            {
                throw new ArgumentException($"対象の動画ファイル拡張子ではありません。 {source}");
            }

            if (!seen.Add(source))
            {
                continue;
            }

            var job = new VideoJob(source, destination ?? source + ".jxl", destination is not null);
            if (job.HasExplicitOutput)
            {
                if (WindowsNames.Equals(job.Source, job.Destination))
                {
                    throw new ArgumentException($"元動画と異なる出力パスを指定してください。 {job.Destination}");
                }

                OutputExists(job, overwrite);
            }

            jobs.Add(job);
        }

        return jobs;
    }

    /// <summary>出力先にファイルがあるか検査し、明示的な上書き先が元動画を指している場合は拒否します。</summary>
    /// <param name="job">元動画と出力先です。</param>
    /// <param name="overwrite">上書きを行う場合は <see langword="true" /> です。</param>
    /// <returns>出力先に既存ファイルがあれば <see langword="true" /> です。</returns>
    /// <exception cref="ArgumentException">明示出力がディレクトリ、または元動画と同一のファイルです。</exception>
    /// <exception cref="IOException">既定の出力先がディレクトリか、出力先の状態を検査できません。</exception>
    internal static bool OutputExists(VideoJob job, bool overwrite)
    {
        var attributes = ReadAttributes(job.Destination);
        if (attributes is null)
        {
            return false;
        }

        if (attributes.Value.HasFlag(FileAttributes.Directory))
        {
            var message = $"出力先がフォルダーです。 {job.Destination}";
            if (job.HasExplicitOutput)
            {
                throw new ArgumentException(message);
            }

            throw new IOException(message);
        }

        if (job.HasExplicitOutput && overwrite && WindowsFileIdentity.AreSame(job.Source, job.Destination))
        {
            throw new ArgumentException($"出力先が元動画と同じファイルを指しています。 {job.Destination}");
        }

        return true;
    }

    private static FileAttributes? ReadAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
