using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace New_FontOverrideCss.Infrastructure;

/// <summary>WindowsのファイルIDを使い、異なるパスが同じ既存ファイルを指すか判定します。</summary>
internal static partial class WindowsFileIdentity
{
    private const int FileIdInfo = 18;

    /// <summary>リンクやパス表記の違いを含め、2つのパスが同じファイルを指すか比較します。</summary>
    /// <param name="first">Windows上に存在する比較元のファイルのパスです。</param>
    /// <param name="second">Windows上に存在する比較先のファイルのパスです。</param>
    /// <returns>ボリューム番号と128ビットのファイルIDが一致する場合は <see langword="true" /> です。</returns>
    /// <exception cref="IOException">ファイルを開けなかったか、WindowsからファイルIDを取得できません。</exception>
    /// <exception cref="UnauthorizedAccessException">ファイルを開く権限がありません。</exception>
    internal static bool AreSame(string first, string second) => Read(first) == Read(second);

    private static FileIdentity Read(string path)
    {
        using var handle = File.OpenHandle(path, share: FileShare.ReadWrite | FileShare.Delete);
        if (GetFileInformationByHandleEx(handle, FileIdInfo, out var identity, (uint)Marshal.SizeOf<FileIdentity>()) ==
            0)
        {
            throw new IOException($"ファイルIDを取得できません。 {path}", new Win32Exception(Marshal.GetLastPInvokeError()));
        }

        return identity;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out FileIdentity information, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FileIdentity(ulong VolumeSerialNumber, ulong IdLow, ulong IdHigh);
}
