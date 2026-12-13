using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Video;

/// <summary>変換の一時表示と、終了後も残す履歴を描き分けます。</summary>
internal static partial class Program
{
    private static bool Interactive =>
        !Console.IsOutputRedirected
        && !string.Equals(
            Environment.GetEnvironmentVariable("TERM"),
            "dumb",
            StringComparison.OrdinalIgnoreCase
        )
        && AnsiConsole.Profile.Capabilities is { Interactive: true, Ansi: true };

    // 結合文字を分断せず、末尾のファイル名を優先して表示する。
    private static string Fit(string text, int cells, bool keepEnd = false)
    {
        if (cells <= 0)
            return "";
        if (text.GetCellWidth() <= cells)
            return text;
        var starts = StringInfo.ParseCombiningCharacters(text);
        var remaining = cells - 1;
        var edge = keepEnd ? text.Length : 0;
        for (var i = 0; i < starts.Length; i++)
        {
            var index = keepEnd ? starts.Length - i - 1 : i;
            var start = starts[index];
            var end = index + 1 == starts.Length ? text.Length : starts[index + 1];
            remaining -= text[start..end].GetCellWidth();
            if (remaining < 0)
                break;
            edge = keepEnd ? start : end;
        }

        return keepEnd ? "…" + text[edge..] : text[..edge] + "…";
    }

    private static Rows Frame(Job job, Snapshot state)
    {
        var width = Math.Max(1, AnsiConsole.Profile.Width - 1);
        var height = AnsiConsole.Profile.Height;
        var compact = width < 58 || height < 13;
        var rows = new List<IRenderable>();
        var counts = $"{state.Done}/{state.Total}";
        var times =
            $"{Clock(state.Sample.Position),8} / {Clock(state.Duration > 0 ? state.Duration : null),8}";
        var inline = width >= 44;
        var reserve = inline ? Math.Max(times.Length, counts.Length) : Math.Max(5, counts.Length);
        var count = Math.Min(44, width - 16 - reserve);

        void Line(string value, Color? color = null)
        {
            rows.Add(
                new Text(Fit(value, width), color.HasValue ? new Style(color.Value) : Style.Plain)
            );
        }

        void Bar(string label, double? ratio, string detail, string color)
        {
            var percent = Percent(ratio);
            var tail = $"  {percent,6}  {detail}";
            if (count < 2)
            {
                Line($"{label} {percent} {detail}");
                return;
            }

            var filled = (int)(count * (ratio ?? 0));
            rows.Add(
                new Markup(
                    $"[bold]{label,-6}[/][{color}]{new string('━', filled)}[/][grey]{new string('─', count - filled)}[/]{tail}"
                )
            );
        }

        Line($"#{job.Id}  {job.Settings.Profile}", Color.Aqua);
        if (height >= 9)
        {
            Line("Input   " + Fit(job.Input, width - 8, true));
            Line("Output  " + Fit(job.Output, width - 8, true));
            Line($"Video   {job.Settings.Video}    Audio  {job.Settings.Audio}");
        }
        else
        {
            Line(Fit(Path.GetFileName(job.Input), width, true));
        }

        if (!compact)
            Line(" ");
        Bar("Queue", (double)state.Done / state.Total, counts, "aqua");
        Bar("File", state.Fraction, inline ? times : "", "green");
        if (!inline && height >= 10)
            Line($"Time  {times}");
        if (!compact)
            Line(" ");
        var size = FileSize(state.Sample.Bytes);
        var elapsed = Clock(state.Elapsed.TotalSeconds);
        if (width >= 51)
        {
            Line($"Speed  {state.Speed,7}   FPS  {state.Fps,7}   Size  {size,10}");
        }
        else
        {
            Line($"Speed {state.Speed,7}  FPS {state.Fps,7}");
            if (height >= 10)
                Line($"Size  {size}");
        }

        Line(width >= 36 ? $"Elapsed {elapsed}    ETA {state.Eta}" : $"ETA {state.Eta}");
        return new Rows(rows);
    }

    private static void History(Job job, string state, string? error = null, TimeSpan? duration = null)
    {
        var elapsed = Clock(duration?.TotalSeconds);
        var prefix = state switch
        {
            "Completed" => "✓",
            "Failed" => "✗",
            "Interrupted" => "!",
            "Removed" => "−",
            _ => "–"
        };
        var name = Path.GetFileName(job.Input);
        var detail = state switch
        {
            "Completed" => $"{FileSize(job.Size)} → {FileSize(job.VerifiedSize)}  {elapsed}",
            "Failed" =>
                $"{error?.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()}  (log {job.Id})",
            "Skipped" => "Output exists",
            _ => elapsed
        };
        var label = $"{prefix} #{job.Id} {state}  ";
        if (Interactive)
        {
            var width = Math.Max(1, AnsiConsole.Profile.Width - 1);
            if (state == "Failed" && detail.GetCellWidth() + label.Length + 14 > width)
                detail = $"log {job.Id}";
            if (state == "Completed" && detail.Length + label.Length + 12 > width)
            {
                label = $"{prefix} #{job.Id} ";
                if (detail.Length + label.Length + 10 > width)
                    detail = elapsed;
            }

            name = Fit(
                name,
                Math.Max(0, width - label.GetCellWidth() - detail.GetCellWidth() - 2),
                true
            );
            Console.WriteLine(Fit($"{label}{name}  {detail}", width));
        }
        else
        {
            Console.WriteLine($"{label}{name}  {detail}");
        }
    }

    /// <summary>ジョブごとに最新の進捗だけを保持し、ワーカーを待たせずに再描画します。</summary>
    private sealed class ProgressDisplay : IDisposable
    {
        private readonly ManualResetEventSlim finished = new();
        private readonly Task? renderer;
        private volatile Snapshot latest;
        private TimeSpan nextLine;
        private volatile bool plain;

        /// <summary>端末が対応するときだけライブ表示を開始します。</summary>
        /// <param name="job">表示する入力、出力、設定を含むジョブです。</param>
        /// <param name="initial">最初の測定値を受け取る前の進捗です。</param>
        internal ProgressDisplay(Job job, Snapshot initial)
        {
            latest = initial;
            if (Interactive)
            {
                renderer = Task.Run(() => Render(job));
            }
            else
            {
                plain = true;
                Console.WriteLine(
                    $"#{job.Id} {job.Settings.Profile} {job.Input} -> {job.Output}\nVideo: {job.Settings.Video}  Audio: {job.Settings.Audio}"
                );
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            finished.Set();
            renderer?.GetAwaiter().GetResult();
            finished.Dispose();
        }

        private void Render(Job job)
        {
            try
            {
                AnsiConsole
                    .Live(Frame(job, latest))
                    .AutoClear(true)
                    .Start(context =>
                    {
                        while (!finished.Wait(500))
                            context.UpdateTarget(Frame(job, latest));
                    });
            }
            catch (Exception)
            {
                // 端末の切断・リサイズなどによる表示エラーを変換失敗にしない。
                plain = true;
            }
        }

        /// <summary>表示用の値を更新します。通常出力では約1秒ごとと最終時に記録します。</summary>
        /// <param name="state">最新の進捗です。</param>
        /// <param name="final">FFmpeg が最後のレコードを報告した場合は true です。</param>
        internal void Report(Snapshot state, bool final)
        {
            latest = state;
            if (plain && (state.Elapsed >= nextLine || final))
            {
                Console.WriteLine(state.Summary());
                nextLine = state.Elapsed + TimeSpan.FromSeconds(1);
            }
        }
    }
}
