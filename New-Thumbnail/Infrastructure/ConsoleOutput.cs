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

    private static IAnsiConsole? InteractiveConsole =>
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

    /// <summary>入力と処理工程を表示しながら、動画1件の処理を実行します。</summary>
    /// <typeparam name="T">動画処理の結果の型です。</typeparam>
    /// <param name="source">処理する動画のパスです。</param>
    /// <param name="number">処理対象の位置です。1から数えます。</param>
    /// <param name="total">バッチ内の対象件数です。</param>
    /// <param name="process">現在の工程を報告するコールバックを受け取る処理です。</param>
    /// <returns><paramref name="process" /> が返した結果です。</returns>
    /// <remarks>ライブ表示は処理の成否にかかわらず呼び出し元に戻る前に終了します。</remarks>
    internal static T ShowProgress<T>(string source, int number, int total, Func<Action<string>, T> process)
    {
        Log($"処理を開始 ({number:N0}/{total:N0}) {source}");
        if (InteractiveConsole is not { } console)
        {
            return process(Log);
        }

        var label = $"{number:N0}/{total:N0} {Path.GetFileName(source)}";
        return console.Status().Start(Markup.Escape(label), context =>
            process(stage => context.Status(Markup.Escape($"{stage} | {label}"))));
    }

    /// <summary>ファイル、メタデータ、外部ツールに起因する処理上の例外を判定します。</summary>
    /// <param name="error">処理中に発生した例外です。</param>
    /// <returns>通常の処理エラーとして報告する例外なら <see langword="true" /> です。</returns>
    internal static bool IsOperationalError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception;
}
