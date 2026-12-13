using System.Runtime.InteropServices;
using Spectre.Console;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>CLIで使う診断の出力と、処理単位で報告する例外の判定を提供します。</summary>
internal static class Diagnostics
{
    private static readonly Lazy<IAnsiConsole> ErrorConsole = new(() => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(Console.Error),
        // このコンソールは標準エラーが端末につながっているときだけ使う。
        Interactive = InteractionSupport.Yes,
    }));

    /// <summary>標準エラーでライブ表示が可能な場合に、進捗と診断で共有するコンソールを取得します。</summary>
    /// <value>標準エラーがANSI対応の対話端末なら共有コンソール、それ以外は <see langword="null" /> です。</value>
    internal static IAnsiConsole? InteractiveErrorConsole =>
        !Console.IsErrorRedirected && ErrorConsole.Value.Profile.Capabilities is { Ansi: true, Interactive: true, }
            ? ErrorConsole.Value
            : null;

    /// <summary>例外がファイル、外部ツール、引数などに起因する処理上の失敗として扱われるか判定します。</summary>
    /// <param name="error">判定する例外です。</param>
    /// <returns>通常の処理エラーとして診断を出す対象なら <see langword="true" />、それ以外は <see langword="false" /> です。</returns>
    internal static bool IsOperationalError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or ExternalException;

    /// <summary>現在のローカル時刻を付けて、進捗や診断の1メッセージを標準エラーに書き込みます。</summary>
    /// <param name="message">時刻に続けて出力する本文です。</param>
    /// <remarks>端末では進捗表示と同じコンソールを通し、ライブ表示中のメッセージをその上に出します。</remarks>
    internal static void Log(string message)
    {
        var line = $"[{DateTimeOffset.Now:HH:mm:ss}] {message}";
        if (InteractiveErrorConsole is { } console)
        {
            console.WriteLine(line);
        }
        else
        {
            Console.Error.WriteLine(line);
        }
    }
}
