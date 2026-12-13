using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Video;

/// <summary>外部プロセスの寿命をワーカーに結び付け、進捗と結果を取得します。</summary>
internal static partial class Program
{
    private static volatile bool cancelled;

    private static volatile bool diskFull;

    [LibraryImport("kernel32", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    private static partial nint CreateJobObject(nint security, nint name);

    [LibraryImport("kernel32", SetLastError = true)]
    private static unsafe partial int SetInformationJobObject(
        nint job,
        int type,
        byte* data,
        int length
    );

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int AssignProcessToJobObject(nint job, nint process);

    private static unsafe void BindWorker()
    {
        // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION。ワーカー自身を先に所属させ、
        // 唯一のハンドルは OS がプロセス終了時に閉じる。
        var job = CreateJobObject(0, 0);
        var data = stackalloc byte[144];
        new Span<byte>(data, 144).Clear();
        *(uint*)(data + 16) = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (
            job == 0
            || SetInformationJobObject(job, 9, data, 144) == 0
            || AssignProcessToJobObject(job, -1) == 0
        )
            throw new Win32Exception();
    }

    private static Process Start(string tool, string[] args)
    {
        var info = new ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        foreach (var a in args)
            info.ArgumentList.Add(a);
        var child = Process.Start(info) ?? throw new IOException($"Cannot launch {tool}");
        if (tool == "ffmpeg")
            try
            {
                child.PriorityClass = ProcessPriorityClass.Idle;
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception)
            {
                // バージョン照会などは優先度の設定前に終了する場合がある。
                if (!child.HasExited)
                    Console.Error.WriteLine($"Warning: Cannot set FFmpeg priority to Idle: {e.Message}");
            }

        return child;
    }

    private static string Capture(string tool, params string[] args)
    {
        using var child = Start(tool, args);
        var errors = child.StandardError.ReadToEndAsync();
        var output = child.StandardOutput.ReadToEnd();
        child.WaitForExit();
        if (child.ExitCode != 0)
            throw new InvalidDataException(errors.Result);
        return output;
    }

    private static string Temporary(Job job)
    {
        return Path.Combine(
            Path.GetDirectoryName(job.Output)!,
            $".{Path.GetFileName(job.Output)}.{Guid.NewGuid():N}.partial"
        );
    }

    private static string[] OutputSettings(Plan p)
    {
        return
        [
            "-map",
            "0",
            "-c",
            "copy",
            .. p.VideoArgs,
            .. p.AudioArgs,
            .. p.Output,
            "-f",
            Formats[p.Ext]
        ];
    }

    private static string[] Arguments(Job j)
    {
        return
        [
            "-nostdin",
            "-nostats",
            "-n",
            "-progress",
            "pipe:1",
            .. j.Settings.Input,
            "-i",
            j.Input,
            .. OutputSettings(j.Settings),
            j.Temp!
        ];
    }

    private static string Command(string[] args)
    {
        return "ffmpeg " + string.Join(" ", args.Select(a => "'" + a.Replace("'", "''") + "'"));
    }

    private static Media Probe(string path)
    {
        var node = JsonNode.Parse(
            Capture(
                "ffprobe",
                "-v",
                "error",
                "-show_entries",
                "format=duration:stream=codec_type:stream_disposition=attached_pic",
                "-of",
                "json",
                path
            )
        )!;
        double.TryParse(
            node["format"]?["duration"]?.ToString(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var seconds
        );
        var types = node["streams"]!
            .AsArray()
            .Select(s =>
                s!["disposition"]?["attached_pic"]?.ToString() == "1"
                    ? "cover"
                    : s["codec_type"]?.ToString() ?? "unknown"
            )
            .Order()
            .ToArray();
        if (!types.Contains("video"))
            throw new InvalidDataException($"No video stream: {path}");
        return new Media(seconds, types);
    }

    private static void CheckStop(Job j)
    {
        if (cancelled || Request("stop") == "now" || Request("remove") == j.Id.ToString())
            throw new OperationCanceledException();
    }

    private static void Encode(Job j, StreamWriter log, double duration, int done, ActiveTimer attempt)
    {
        var args = Arguments(j);
        log.WriteLine(Command(args));

        int Total()
        {
            return done + int.Parse(Scalar($"SELECT COUNT(*) FROM jobs WHERE {Active}")!);
        }

        var sample = new EncodeSample();
        using var display = new ProgressDisplay(
            j,
            new Snapshot(done, Total(), duration, attempt.Elapsed, sample)
        );
        // 速度には入力検査やジョブ準備の時間を含めない。
        var encoder = new ActiveTimer();
        using var child = Start("ffmpeg", args);

        var stderr = Task.Run(async () =>
        {
            while (await child.StandardError.ReadLineAsync() is string line)
            {
                if (line.Contains("No space left", StringComparison.OrdinalIgnoreCase))
                    diskFull = true;
                log.WriteLine(line);
            }
        });
        var values = new Dictionary<string, string>();
        var nextSave = TimeSpan.Zero;
        var nextRefresh = TimeSpan.Zero;

        void Update(bool final = false)
        {
            var elapsed = attempt.Elapsed;
            if (!final && elapsed < nextRefresh)
                return;
            nextRefresh = elapsed + TimeSpan.FromMilliseconds(400);
            var state = new Snapshot(done, Total(), duration, elapsed, sample);
            display.Report(state, final);
            if (elapsed >= nextSave || final)
            {
                Save(j with { Progress = state.Summary() });
                nextSave = elapsed + TimeSpan.FromSeconds(1);
            }
        }

        try
        {
            var next = child.StandardOutput.ReadLineAsync();
            while (true)
            {
                if (!next.Wait(200))
                {
                    if (stderr.IsFaulted)
                        stderr.GetAwaiter().GetResult();
                    CheckStop(j);
                    Update();
                    continue;
                }

                if (next.Result is not string line)
                    break;
                next = child.StandardOutput.ReadLineAsync();
                var eq = line.IndexOf('=');
                if (eq < 0)
                    continue;
                values[line[..eq]] = line[(eq + 1)..].Trim();
                if (!line.StartsWith("progress="))
                    continue;
                CheckStop(j);
                sample = EncodeSample.Parse(values, encoder.RateCorrection());
                values.Clear();
                Update(line == "progress=end");
            }

            while (!child.WaitForExit(200))
                CheckStop(j);
        }
        finally
        {
            if (!child.HasExited)
                child.Kill(true);
            child.WaitForExit();
            stderr.GetAwaiter().GetResult();
            log.WriteLine($"FFmpeg exit: {child.ExitCode}");
        }

        CheckStop(j);
        if (child.ExitCode != 0)
            throw new IOException($"FFmpeg exit {child.ExitCode}. See {LogPath(j, j.Attempt)}");
    }

    /// <summary>通常映像の有無、各種ストリーム数、再生時間を検証に使用します。</summary>
    private sealed record Media(double Duration, string[] Types);
}
