using Spectre.Console;
using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;

namespace Convert_ArchiveToCb7.Infrastructure;

/// <summary>アーカイブ1件の工程と画像の完了枚数を標準エラーに表示します。</summary>
/// <remarks>端末では1行を更新し、リダイレクト時やライブ表示に対応しない端末では行単位のログを出します。</remarks>
internal sealed class ArchiveProgress
{
    private readonly string label;
    private readonly ProgressTask? task;

    private ArchiveProgress(string label, ProgressTask? task = null)
    {
        this.label = label;
        this.task = task;
    }

    /// <summary>処理順と入力パスを表示し、アーカイブ1件の変換を呼び出し元のスレッドで実行します。</summary>
    /// <param name="source">処理するアーカイブの絶対パスです。</param>
    /// <param name="number">バッチ内での対象の位置です。1から数えます。</param>
    /// <param name="total">バッチ内のアーカイブの総数です。</param>
    /// <param name="convert">進捗を報告しながら同期的に変換する処理です。</param>
    /// <remarks>成功、失敗、中断のいずれでも、呼び出し元に戻る前にライブ表示を片付けます。</remarks>
    internal static void Run(string source, int number, int total, Action<ArchiveProgress> convert)
    {
        var label = $"{number:N0}/{total:N0} {Path.GetFileName(source)}";
        Log($"処理を開始 ({number:N0}/{total:N0}) {source}");

        if (InteractiveErrorConsole is not { } console)
        {
            convert(new ArchiveProgress(label));
            return;
        }

        console.Progress()
            .AutoClear(true)
            .Columns(new SpinnerColumn(), new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn())
            .Start(context =>
            {
                var task = context.AddTask(Markup.Escape(label)).IsIndeterminate();
                convert(new ArchiveProgress(label, task));
            });
    }

    /// <summary>完了量を計測しない工程に切り替えます。</summary>
    /// <param name="stage">現在の工程を説明する表示文です。</param>
    internal void ReportStage(string stage)
    {
        if (task is null)
        {
            Log(stage);
            return;
        }

        task.IsIndeterminate = true;
        task.Value = 0;
        task.Description = Markup.Escape($"{stage} | {label}");
    }

    /// <summary>変換済み画像の枚数と画像変換の進捗バーを更新します。</summary>
    /// <param name="completed">収録する画像の選択まで完了した枚数です。開始時は0です。</param>
    /// <param name="total">アーカイブ内で変換を試みる画像の総数です。1以上を指定します。</param>
    /// <remarks>並列変換から呼び出す場合は呼び出し元で直列化します。行単位のログでは途中経過を約10回に間引きます。</remarks>
    internal void ReportImages(int completed, int total)
    {
        var status = $"画像変換 {completed:N0} / {total:N0} 枚";
        if (task is null)
        {
            var interval = (total + 9L) / 10;
            if (completed > 0 && (completed == total || completed % interval == 0))
            {
                Log(status);
            }

            return;
        }

        task.MaxValue = total;
        task.Value = completed;
        task.Description = Markup.Escape($"{status} | {label}");
        task.IsIndeterminate = false;
    }
}
