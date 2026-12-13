using System.Text;
using ConsoleAppFramework;
using Convert_ToCb7.Commands;
using static Convert_ToCb7.Infrastructure.Diagnostics;

namespace Convert_ToCb7;

/// <summary>サブコマンドの登録と、CLI全体に共通するコンソールの設定を行います。</summary>
internal static class Program
{
    /// <summary>標準出力をUTF-8に設定し、Windows Shellを呼び出せるSTAのメインスレッドでコマンドを実行します。</summary>
    /// <param name="args">実行ファイル名を除いたコマンドライン引数です。</param>
    [STAThread]
    private static void Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);

        // コマンドの実行前に起きた引数エラーも、従来どおり標準エラーと終了コード2で報告する。
        ConsoleApp.LogError = message =>
        {
            Log($"エラー {message}");
            Environment.ExitCode = 2;
        };

        var app = ConsoleApp.Create();
        app.Add("archive", ArchiveCommand.Run);
        app.Run(args);
    }
}
