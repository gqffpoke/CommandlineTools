using System.Globalization;
using System.Text.RegularExpressions;
using static Convert_ArchiveToCb7.Infrastructure.ProcessRunner;
using static Convert_ArchiveToCb7.Infrastructure.WindowsFileSystem;

namespace Convert_ArchiveToCb7.Archives;

/// <summary>アーカイブと展開先の一覧を読み取り、収録内容を照合します。</summary>
/// <remarks>一覧のキーは相対パスで、値はファイルのバイト数またはフォルダーを表す <c>-1</c> です。</remarks>
internal static class ArchiveManifest
{
    private static readonly Regex ReservedName = new(
        @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])(?:\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly char[] InvalidNameCharacters = Path.GetInvalidFileNameChars();

    /// <summary>7-Zipの収録一覧を読み取り、各項目をWindowsのファイルシステム上に展開できるか検査します。</summary>
    /// <param name="sevenZip">利用可能な <c>7z.exe</c> の絶対パスです。</param>
    /// <param name="archive">アーカイブの絶対パスです。親フォルダーは7-Zipの作業フォルダーに使います。</param>
    /// <param name="expectedTypes">ヘッダーの形式名に許容する7-Zipの識別子です。</param>
    /// <param name="token">外部ツールの実行と収録項目の読み取りを中断するためのトークンです。</param>
    /// <returns>親フォルダーを補った収録一覧です。収録項目がなければ空の辞書を返します。</returns>
    /// <exception cref="IOException">親フォルダーを特定できないか、7-Zipがエラーを返しました。</exception>
    /// <exception cref="InvalidDataException">形式や一覧を解釈できないか、暗号化、分割、リンク、無効な名前または同名の項目を検出しました。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token" /> によって読み取りが中断されました。</exception>
    internal static Dictionary<string, long> ReadManifest(
        string sevenZip, string archive, string[] expectedTypes, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(archive) ?? throw new IOException("アーカイブの親フォルダーがありません。");
        var listing = RunTool(sevenZip, directory, token, "l", "-slt", "-sccUTF-8", "-bsp0", "-p-", "--", archive)
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        return ParseListing(listing, archive, expectedTypes, token);
    }

    internal static Dictionary<string, long> ParseListing(
        string listing, string archive, string[] expectedTypes, CancellationToken token)
    {
        const string separator = "\n----------\n";
        var endOfHeader = listing.IndexOf(separator, StringComparison.Ordinal);
        if (endOfHeader < 0)
        {
            throw new InvalidDataException($"収録一覧を読み取れませんでした。 {archive}");
        }

        var header = listing[..endOfHeader].Split('\n');
        const string typeLabel = "Type = ";
        var type =
            header.FirstOrDefault(line => line.StartsWith(typeLabel, StringComparison.Ordinal))?[typeLabel.Length..];
        if (!expectedTypes.Contains(type, WindowsNames))
        {
            throw new InvalidDataException($"想定した形式のアーカイブを読み取れませんでした。 {archive}");
        }

        const string volumeLabel = "Volumes = ";
        if (header.Any(line => line is "Multivolume = +" or "Volume = +" or "Encrypted = +" ||
                               (line.StartsWith(volumeLabel, StringComparison.Ordinal) &&
                                int.TryParse(line.AsSpan(volumeLabel.Length), out var count) && count != 1)))
        {
            throw new InvalidDataException($"暗号化または分割されたアーカイブです。 {archive}");
        }

        // ディレクトリは値 -1、ファイルはバイト数で区別する。
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        var blocks = listing[(endOfHeader + separator.Length)..].Trim('\n')
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            token.ThrowIfCancellationRequested();
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in block.Split('\n'))
            {
                var equals = line.IndexOf(" = ", StringComparison.Ordinal);
                if (equals <= 0 || !fields.TryAdd(line[..equals], line[(equals + 3)..]))
                {
                    throw new InvalidDataException($"収録項目の情報を解析できませんでした。 {archive}");
                }
            }

            var attributes = fields.GetValueOrDefault("Attributes", "");
            var isDirectory = fields.GetValueOrDefault("Folder") == "+" || attributes.StartsWith('D');
            var name = fields.GetValueOrDefault("Path", "").Replace('/', '\\');
            if (isDirectory)
            {
                name = name.TrimEnd('\\');
            }

            if (fields.GetValueOrDefault("Encrypted") == "+" ||
                fields.GetValueOrDefault("Split Before") == "+" || fields.GetValueOrDefault("Split After") == "+")
            {
                throw new InvalidDataException($"暗号化または分割された項目があります。 {name}");
            }

            if (fields.GetValueOrDefault("Symbolic Link", "").Length != 0 ||
                fields.GetValueOrDefault("Hard Link", "").Length != 0 ||
                fields.GetValueOrDefault("Reparse", "").Length != 0 ||
                Regex.IsMatch(attributes, @"(?:^| )l[rwxstST-]{9}", RegexOptions.CultureInvariant))
            {
                throw new InvalidDataException($"リンクが収録されています。 {name}");
            }

            if (name.Split('\\').Any(component => component.Length == 0 || component.EndsWith('.') ||
                                                  component.EndsWith(' ') ||
                                                  component.IndexOfAny(InvalidNameCharacters) >= 0 ||
                                                  ReservedName.IsMatch(component)))
            {
                throw new InvalidDataException($"Windowsで展開できない収録パスです。 {name}");
            }

            if (!long.TryParse(fields.GetValueOrDefault("Size"), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var size))
            {
                throw new InvalidDataException($"収録サイズを読み取れませんでした。 {name}");
            }

            if (!result.TryAdd(name, isDirectory ? -1 : size))
            {
                throw new InvalidDataException($"同じパスが複数収録されています。 {name}");
            }
        }

        // ZIPなどではディレクトリ自体の記録が省略されるため、親を補ってから照合する。
        foreach (var name in result.Keys.ToArray())
        {
            var parent = Path.GetDirectoryName(name);
            while (!string.IsNullOrEmpty(parent))
            {
                if (!result.TryAdd(parent, -1))
                {
                    if (result[parent] != -1)
                    {
                        throw new InvalidDataException($"ファイルとフォルダーのパスが衝突しています。 {parent}");
                    }

                    break;
                }

                parent = Path.GetDirectoryName(parent);
            }
        }

        var windowsPaths = new HashSet<string>(WindowsNames);
        foreach (var name in result.Keys)
        {
            if (!windowsPaths.Add(name))
            {
                throw new InvalidDataException($"Windowsで同名になる項目が収録されています。 {name}");
            }
        }

        return result;
    }

    /// <summary>展開先の内容を、隠し項目も含めて再帰的に読み取ります。</summary>
    /// <param name="root">展開先のルートフォルダーです。</param>
    /// <param name="token">列挙を中断するためのトークンです。</param>
    /// <returns>ルートフォルダーからの相対パスをキーにした一覧です。ルート直下に項目がなければ空の辞書を返します。</returns>
    /// <exception cref="InvalidDataException">展開先で再解析ポイントを検出しました。</exception>
    /// <exception cref="IOException">項目の列挙やサイズの読み取りに失敗しました。</exception>
    /// <exception cref="UnauthorizedAccessException">展開先の内容へのアクセスが許可されていません。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token" /> によって列挙が中断されました。</exception>
    internal static Dictionary<string, long> ReadTree(string root, CancellationToken token)
    {
        var entries = new Dictionary<string, long>(StringComparer.Ordinal);
        var directories = new Stack<DirectoryInfo>();
        directories.Push(new DirectoryInfo(root));
        while (directories.TryPop(out var directory))
        {
            foreach (var item in directory.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new InvalidDataException($"展開先にリンクが見つかりました。 {item.FullName}");
                }

                var relative = Path.GetRelativePath(root, item.FullName);
                if (item is DirectoryInfo child)
                {
                    entries.Add(relative, -1);
                    directories.Push(child);
                }
                else if (item is FileInfo file)
                {
                    entries.Add(relative, file.Length);
                }
            }
        }

        return entries;
    }

    /// <summary>期待した相対パス、項目の種類、ファイルのバイト数が実際の一覧と一致することを確認します。</summary>
    /// <param name="expected">展開または再圧縮で得られるべき収録一覧です。</param>
    /// <param name="actual">検証対象から読み取った一覧です。パスの表記まで照合するため、キーは序数比較を使います。</param>
    /// <param name="stage">不一致の診断に含める処理段階の名前です。</param>
    /// <exception cref="InvalidDataException">パス、項目の種類、サイズ、または項目数が一致しません。</exception>
    internal static void AssertSameManifest(Dictionary<string, long> expected, Dictionary<string, long> actual,
        string stage)
    {
        foreach (var (name, size) in expected)
        {
            if (!actual.TryGetValue(name, out var found) || found != size)
            {
                throw new InvalidDataException($"{stage}のパス、項目の種類、またはサイズが一致しません。 {name}");
            }
        }

        if (expected.Count != actual.Count)
        {
            throw new InvalidDataException($"{stage}の項目数が一致しません。");
        }
    }
}
