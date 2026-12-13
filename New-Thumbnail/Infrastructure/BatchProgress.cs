using System.Diagnostics;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace New_Thumbnail.Infrastructure;

internal enum JobStatus : byte
{
    Pending,
    Running,
    Succeeded,
    Skipped,
    Failed,
    Canceled,
}

/// <summary>動画ごとの結果を記録し、端末描画と入力順のパス出力を調停します。</summary>
internal sealed class BatchProgress(IReadOnlyList<VideoJob> videos, TextWriter? output = null)
{
    private readonly Lock gate = new();
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly JobStatus[] states = new JobStatus[videos.Count];
    private readonly SortedDictionary<int, (TimeSpan Start, string Stage)> active = [];
    private readonly Queue<string> messages = [];
    private readonly TextWriter stdout = output ?? Console.Out;
    private IAnsiConsole? console = output is null ? ConsoleOutput.InteractiveConsole : null;
    private int succeeded;
    private int skipped;
    private int next;

    internal int Failed { get; private set; }

    internal void Start(int index)
    {
        lock (gate)
        {
            states[index] = JobStatus.Running;
            active.Add(index, (elapsed.Elapsed, "出力を確認"));
            if (console is null)
            {
                ConsoleOutput.Log($"開始 {Label(index)}");
            }
        }
    }

    private string Label(int index) => $"({index + 1:N0}/{videos.Count:N0}) {videos[index].Source}";

    internal void Report(int index, string stage)
    {
        lock (gate)
        {
            active[index] = (active[index].Start, stage);
            if (console is null)
            {
                ConsoleOutput.Log($"{stage} {Label(index)}");
            }
        }
    }

    internal void Log(string message)
    {
        lock (gate)
        {
            if (console is null)
            {
                ConsoleOutput.Log(message);
            }
            else
            {
                messages.Enqueue(message);
            }
        }
    }

    internal void Complete(int index, JobStatus result, string? detail = null)
    {
        lock (gate)
        {
            states[index] = result;
            active.Remove(index);
            switch (result)
            {
                case JobStatus.Succeeded:
                    succeeded++;
                    if (console is null)
                    {
                        ConsoleOutput.Log($"成功 {Label(index)}");
                    }

                    break;
                case JobStatus.Skipped:
                    skipped++;
                    Log($"スキップ {detail}");
                    break;
                case JobStatus.Failed:
                    Failed++;
                    Log($"エラー {detail}");
                    break;
            }

            if (console is null || Console.IsOutputRedirected)
            {
                WritePaths();
            }
        }
    }

    private bool Ready => next < states.Length && states[next] is not (JobStatus.Pending or JobStatus.Running);

    private void WritePaths()
    {
        while (Ready)
        {
            if (states[next] == JobStatus.Succeeded)
            {
                stdout.WriteLine(videos[next].Destination);
            }

            next++;
        }
    }

    private void Flush()
    {
        while (messages.TryDequeue(out var message))
        {
            ConsoleOutput.Log(message);
        }

        WritePaths();
    }

    // Liveの所有者だけが端末に書く。永続的な行はAutoClearの完了後に出す。
    internal async Task DisplayAsync(Task processing)
    {
        if (console is { } terminal && !processing.IsCompleted)
        {
            try
            {
                if (videos.Count == 1)
                {
                    await terminal.Status().StartAsync(SingleLabel(), async context =>
                    {
                        while (!processing.IsCompleted)
                        {
                            await Task.WhenAny(processing, Task.Delay(250));
                            context.Status(SingleLabel());
                        }
                    });
                }
                else
                {
                    await DisplayBatchAsync(terminal, processing);
                }
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException)
            {
                lock (gate)
                {
                    console = null;
                    Console.Error.WriteLine($"警告 進捗表示を終了しました。 {error.Message}");
                }
            }
        }

        await processing;
    }

    private async Task DisplayBatchAsync(IAnsiConsole terminal, Task processing)
    {
        while (!processing.IsCompleted)
        {
            await terminal.Live(Frame(terminal.Profile.Width)).AutoClear(true).StartAsync(async context =>
            {
                while (!processing.IsCompleted)
                {
                    await Task.WhenAny(processing, Task.Delay(250));
                    lock (gate)
                    {
                        if (messages.Count > 0 || Ready || processing.IsCompleted)
                        {
                            break;
                        }
                    }

                    context.UpdateTarget(Frame(terminal.Profile.Width));
                }
            });

            lock (gate)
            {
                Flush();
            }
        }
    }

    private string SingleLabel()
    {
        lock (gate)
        {
            var stage = active.TryGetValue(0, out var item) ? item.Stage : "出力を確認";
            return Markup.Escape($"{stage} | 1/1 {Path.GetFileName(videos[0].Source)}");
        }
    }

    private static string Clock(TimeSpan time) => $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";

    private IRenderable Frame(int width)
    {
        lock (gate)
        {
            var total = videos.Count;
            var done = succeeded + skipped + Failed;
            var now = elapsed.Elapsed;
            var filled = (int)(20L * done / total);
            var bar = new string('━', filled) + new string('─', 20 - filled);
            var summary = new Markup($"全体 {bar} {100L * done / total}%  {done:N0}/{total:N0}  [grey]{Clock(now)}[/]\n" +
                $"[green]成功 {succeeded:N0}件[/]  [yellow]スキップ {skipped:N0}件[/]  [red]失敗 {Failed:N0}件[/]  [cyan]実行中 {active.Count}件[/]");
            var table = new Table().Border(TableBorder.None).AddColumns("#", "ファイル名", "処理状況", "経過時間");
            foreach (var (index, item) in active)
            {
                var name = Path.GetFileName(videos[index].Source);
                var max = Math.Max(4, (width - 50) / 2);
                if (name.Length > max)
                {
                    name = name[..(char.IsHighSurrogate(name[max - 1]) ? max - 1 : max)] + "…";
                }

                table.AddRow($"{index + 1}", Markup.Escape(name), item.Stage, $"[grey]{Clock(now - item.Start)}[/]");
            }

            return new Rows(summary, table);
        }
    }

    internal void Finish(bool interrupted)
    {
        lock (gate)
        {
            var canceled = active.Count;
            var pending = states.Length - succeeded - skipped - Failed - canceled;
            for (var i = next; i < states.Length; i++)
            {
                if (states[i] is JobStatus.Pending or JobStatus.Running)
                {
                    states[i] = JobStatus.Canceled;
                }
            }

            Flush();
            ConsoleOutput.Log($"成功 {succeeded:N0} 件、スキップ {skipped:N0} 件、失敗 {Failed:N0} 件" +
                (interrupted ? $"、中断 {canceled:N0} 件、未開始 {pending:N0} 件" : ""));
        }
    }
}
