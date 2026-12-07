using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>Windowsでのパス比較、フォルダーの列挙、一時項目の片付けに共通の規則を提供します。</summary>
internal static class WindowsFileSystem
{
    /// <summary>ファイル名とパスに大文字小文字を区別しない序数比較を適用します。</summary>
    internal static readonly StringComparer WindowsNames = StringComparer.OrdinalIgnoreCase;

    /// <summary>再解析ポイントを除いて再帰的に列挙し、アクセスを拒否された場合にエラーを伝える設定です。</summary>
    /// <remarks>同じ設定を入力検索と作業フォルダーの片付けで共有します。</remarks>
    internal static readonly EnumerationOptions RecursiveFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    /// <summary>一時項目の片付けを試み、処理上の失敗を警告として標準エラーへ出力します。</summary>
    /// <param name="path">片付けに失敗した場合に診断へ含めるパスです。</param>
    /// <param name="action">対象を片付ける操作です。処理エラーと判定された例外以外は呼び出し元へ伝わります。</param>
    internal static void TryCleanup(string path, Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (IsOperationalError(error))
        {
            Log($"警告 一時項目を削除できませんでした。 {path} | {error.Message}");
        }
    }
}
