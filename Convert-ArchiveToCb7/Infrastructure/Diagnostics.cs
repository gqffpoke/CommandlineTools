using System.Runtime.InteropServices;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>CLIで使う診断の出力と、処理単位で報告する例外の判定を提供します。</summary>
internal static class Diagnostics
{
    /// <summary>例外がファイル、外部ツール、引数などに起因する処理上の失敗として扱われるか判定します。</summary>
    /// <param name="error">判定する例外です。</param>
    /// <returns>通常の処理エラーとして診断を出す対象なら <see langword="true"/>、それ以外は <see langword="false"/> です。</returns>
    internal static bool IsOperationalError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or ExternalException;

    /// <summary>現在のローカル時刻を付けて、進捗や診断の1メッセージを標準エラーに書き込みます。</summary>
    /// <param name="message">時刻に続けて出力する本文です。</param>
    internal static void Log(string message) => Console.Error.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] {message}");
}
