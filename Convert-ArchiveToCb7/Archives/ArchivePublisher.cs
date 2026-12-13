using Convert_ArchiveToCb7.Infrastructure;
using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;

namespace Convert_ArchiveToCb7.Archives;

/// <summary>検証済みCB7を確定します。元入力の退避は呼び出し側が行います。</summary>
internal static class ArchivePublisher
{
    /// <summary>検証済みの仮ファイルを、入力と異なる最終パスへ移します。</summary>
    /// <param name="staged">整合性と収録内容を検証した仮ファイルのパスです。</param>
    /// <param name="destination">最終パスです。同名の出力があれば先にゴミ箱へ移します。</param>
    /// <param name="recycle">既存の出力をゴミ箱へ移す処理です。</param>
    /// <exception cref="IOException">既存の出力が再解析ポイントか、ゴミ箱への移動を確認できないか、仮ファイルを確定できません。</exception>
    /// <exception cref="System.Runtime.InteropServices.COMException">既存の出力をゴミ箱へ移す際にWindows Shellの呼び出しが失敗しました。</exception>
    internal static void Publish(string staged, string destination, Action<string> recycle)
    {
        if (File.Exists(destination))
        {
            if (File.GetAttributes(destination).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"出力先を通常のファイルとして扱えません。 {destination}");
            }

            Log($"警告 既存の出力ファイルをゴミ箱へ移します。 {destination}");
            recycle(destination);
        }

        File.Move(staged, destination);
    }

    /// <summary>元CB7の退避後に同じパスを使います。競合時は検証済みの仮ファイルを残します。</summary>
    internal static void PublishAfterSourceRemoval(ConversionWorkspace workspace, string destination)
    {
        var staged = workspace.StagedArchive;
        try
        {
            File.Move(staged, destination);
        }
        catch (Exception error) when (IsOperationalError(error))
        {
            workspace.PreserveStagedArchive();
            throw new IOException(
                $"置換先に確定できませんでした。元CB7はゴミ箱、新しいCB7は検証済みの仮ファイルにあります。 {staged} | {error.Message}",
                error);
        }
    }
}
