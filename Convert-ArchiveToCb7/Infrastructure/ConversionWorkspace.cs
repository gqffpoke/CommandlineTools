using static Convert_ArchiveToCb7.Infrastructure.WindowsFileSystem;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>変換1件の作業ツリーと、出力先と同じボリューム上の仮ファイルを管理します。</summary>
internal sealed class ConversionWorkspace : IDisposable
{
    private readonly string temp;
    private bool keepStaged;

    internal string Root { get; }
    internal string Tree { get; }
    internal string DestinationDirectory { get; }
    internal string StagedArchive { get; }

    // 実際のディレクトリ作成は、収録一覧の検証後と圧縮直前まで遅らせる。
    internal ConversionWorkspace(string destination)
    {
        DestinationDirectory =
            Path.GetDirectoryName(destination) ?? throw new IOException("出力先の親フォルダーを取得できません。");
        temp = Path.GetFullPath(Environment.GetEnvironmentVariable("TEMP") ?? Path.GetTempPath());
        if (!Directory.Exists(temp))
        {
            throw new DirectoryNotFoundException($"一時フォルダーを確認してください。 {temp}");
        }

        var id = Guid.NewGuid().ToString("N");
        Root = Path.Combine(temp, $"cb7-work-{id}");
        Tree = Path.Combine(Root, "tree");
        StagedArchive = Path.Combine(DestinationDirectory, $".cb7-part-{id}.tmp");
    }

    internal void PreserveStagedArchive() => keepStaged = true;

    public void Dispose()
    {
        if (!keepStaged && Directory.Exists(DestinationDirectory))
        {
            TryCleanup(StagedArchive, () => File.Delete(StagedArchive));
        }

        TryCleanup(Root, () => RemoveWorkspace(Root, temp));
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
