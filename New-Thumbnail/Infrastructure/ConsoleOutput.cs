using System.ComponentModel;
using Spectre.Console;

namespace New_Thumbnail.Infrastructure;

/// <summary>変換の進捗と診断を標準エラーへ出力します。</summary>
internal static class ConsoleOutput
{
    private static readonly Lazy<IAnsiConsole> ErrorConsole = new(() => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(Console.Error),
        Interactive = InteractionSupport.Yes,
    }));

    internal static IAnsiConsole? InteractiveConsole =>
        !Console.IsErrorRedirected && ErrorConsole.Value.Profile.Capabilities is { Ansi: true, Interactive: true, }
            ? ErrorConsole.Value
            : null;

    /// <summary>現在のローカル時刻を付けてメッセージを標準エラーへ書きます。</summary>
    /// <param name="message">診断または進捗の本文です。</param>
    internal static void Log(string message)
    {
        var line = $"[{DateTimeOffset.Now:HH:mm:ss}] {message}";
        if (InteractiveConsole is { } console)
        {
            console.WriteLine(line);
        }
        else
        {
            Console.Error.WriteLine(line);
        }
    }

    /// <summary>ファイル、メタデータ、外部ツールに起因する処理上の例外を判定します。</summary>
    /// <param name="error">処理中に発生した例外です。</param>
    /// <returns>通常の処理エラーとして報告する例外なら <see langword="true" /> です。</returns>
    internal static bool IsOperationalError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception;
}
