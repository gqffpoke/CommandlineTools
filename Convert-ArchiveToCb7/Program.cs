using System.Text;
using ConsoleAppFramework;
using Convert_ArchiveToCb7.Archives;
using Convert_ArchiveToCb7.Images;
using Convert_ArchiveToCb7.Infrastructure;
using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;

namespace Convert_ArchiveToCb7;

/// <summary>ルートコマンドの登録と、CLI全体に共通するコンソールの設定を行います。</summary>
internal static class Program
{
    private const string DefaultSevenZip = @"C:\Program Files\7-Zip\7z.exe";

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

        ConsoleApp.Run(args, Run);
    }

    /// <summary>
    ///     ZIP、CBZ、7z、RAR、CBR、CB7内の画像をJPEG XLに変換してCB7を作成します。
    ///     出力先を省略すると元と同じフォルダーに作成します。既定では変換結果を検証してから元アーカイブをゴミ箱へ移します。
    ///     対応画像は元画像と変換結果を比較し、最小のものを収録します。同サイズなら元画像を優先します。
    /// </summary>
    /// <param name="context">-- より後ろの入力パスを受け取るためのコンテキストです。</param>
    /// <param name="dryRun">入力と出力の対応だけを表示します。</param>
    /// <param name="verbose">作業フォルダーと画像ごとの変換結果も表示します。</param>
    /// <param name="includeCb7">フォルダーの再帰検索で見つかったCB7も処理します。</param>
    /// <param name="keepSource">CB7以外の元ファイルを変換後も保持します。CB7の入力は変換結果の検証後にゴミ箱へ移します。</param>
    /// <param name="retryWithoutJpegReconstruction">JPEGのビット列復元データを作れない場合に、そのデータを省いて一度だけ再試行します。</param>
    /// <param name="jobs">同時に変換する画像の最大数です。既定は論理CPU数と4の小さい方です。</param>
    /// <param name="sevenZip">7z.exeの絶対パスです。</param>
    /// <param name="output">出力ファイルのパスです。入力としてファイル1件を直接指定した場合に使えます。</param>
    /// <param name="paths">入力ファイルまたは再帰検索するフォルダーです。-- より後ろも入力パスとして扱います。</param>
    /// <returns>成功または対象なしは <c>0</c>、処理エラーは <c>1</c>、引数エラーは <c>2</c>、ユーザーによる中断は <c>130</c> です。</returns>
    /// <remarks>
    ///     WindowsのSTAスレッドで呼び出します。アーカイブ単位のエラーは診断を出力して次の入力の処理へ進みます。
    ///     進捗は標準エラーに、ドライランの対応や変換後のパスは標準出力に書き込みます。
    ///     <c>Ctrl+C</c> は実行中の処理にキャンセルを要求します。
    /// </remarks>
    [Command("")]
    public static int Run(
        ConsoleAppContext context,
        bool dryRun,
        bool verbose,
        bool includeCb7,
        bool keepSource,
        bool retryWithoutJpegReconstruction,
        int? jobs = null,
        string sevenZip = DefaultSevenZip,
        string? output = null,
        [Argument] params string[] paths)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += Cancel;
        try
        {
            if (jobs is < 1)
            {
                throw new ArgumentException("--jobsには1以上の整数を指定してください。");
            }

            if (paths.Length == 0 && context.EscapedArguments.IsEmpty)
            {
                throw new ArgumentException("入力パスを指定してください。使い方は --help で表示します。");
            }

            if (!OperatingSystem.IsWindows())
            {
                throw new IOException("このコマンドはWindows用です。");
            }

            var token = cancellation.Token;
            var archives = ArchiveFinder.Find([.. paths, .. context.EscapedArguments,], includeCb7, output, token);
            if (archives.Count == 0)
            {
                Log("対象のアーカイブは見つかりませんでした。");
            }

            if (dryRun || archives.Count == 0)
            {
                foreach (var archive in archives)
                {
                    Console.WriteLine($"{archive.Source} → {archive.Destination}");
                }

                return 0;
            }

            if (!Path.IsPathFullyQualified(sevenZip) || !File.Exists(sevenZip))
            {
                throw new ArgumentException($"7z.exeの絶対パスを確認してください。 {sevenZip}");
            }

            var imageConverter = new ImageConverter(
                jobs ?? Math.Min(4, Environment.ProcessorCount), verbose, retryWithoutJpegReconstruction, token);
            var archiveConverter = new ArchiveConverter(sevenZip, imageConverter, verbose, keepSource);
            var failed = false;
            var number = 0;
            foreach (var archive in archives)
            {
                token.ThrowIfCancellationRequested();
                number++;
                try
                {
                    ArchiveProgress.Run(archive.Source, number, archives.Count,
                        progress => archiveConverter.ConvertArchive(archive, progress, token));
                    Console.WriteLine(archive.Destination);
                }
                catch (Exception error) when (IsOperationalError(error))
                {
                    failed = true;
                    Log($"エラー {archive.Source} | {error.Message}");
                }
            }

            token.ThrowIfCancellationRequested();
            return failed ? 1 : 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Log("処理を中断しました。");
            return 130;
        }
        catch (Exception error) when (IsOperationalError(error))
        {
            Log($"エラー {error.Message}");
            return error is ArgumentException ? 2 : 1;
        }
        catch (Exception error)
        {
            Log($"エラー {error}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= Cancel;
        }

        // 外部プロセスの停止と作業フォルダーの片付けが終わるまで終了を遅らせる。
        void Cancel(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            cancellation.Cancel();
        }
    }
}
