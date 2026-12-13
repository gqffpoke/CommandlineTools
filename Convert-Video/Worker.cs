using System.ComponentModel;
using Microsoft.Data.Sqlite;

namespace Video;

/// <summary>変換を直列に実行し、中断した確定処理を再開します。</summary>
internal static partial class Program
{
    private static void CheckInput(Job j)
    {
        var file = new FileInfo(j.Input);
        if (!file.Exists || file.Length != j.Size || file.LastWriteTimeUtc.Ticks != j.Modified)
            throw new InvalidDataException(
                $"Source missing or changed since registration: {j.Input} (expected {j.Size} bytes, {new DateTime(j.Modified, DateTimeKind.Utc):O})."
            );
    }

    private static void Cleanup(Job j)
    {
        if (j.Temp != null && File.Exists(j.Temp))
            File.Delete(j.Temp);
    }

    private static void Finish(Job j, string state, ActiveTimer? attempt, string? error = null)
    {
        Save(j with { State = state, Finished = DateTime.UtcNow, Error = error });
        History(j, state, error, attempt?.Elapsed);
    }

    private static void Publish(Job j, ActiveTimer? attempt)
    {
        var temp = j.Temp!;
        if (File.Exists(temp))
        {
            var candidate = new FileInfo(temp);
            if (
                candidate.Length != j.VerifiedSize
                || candidate.LastWriteTimeUtc.Ticks != j.VerifiedTime
            )
                throw new IOException($"Temporary file changed: {temp}");
            CheckInput(j);
            if (File.Exists(j.Output))
            {
                if (!j.Overwrite)
                {
                    Cleanup(j);
                    Finish(j, "Skipped", attempt);
                    return;
                }

                if (File.Exists(j.Backup))
                    throw new IOException($"Ambiguous backup: {j.Backup}");
                File.Replace(temp, j.Output, j.Backup);
            }
            else
            {
                try
                {
                    File.Move(temp, j.Output);
                }
                catch (IOException) when (!j.Overwrite && File.Exists(j.Output))
                {
                    Cleanup(j);
                    Finish(j, "Skipped", attempt);
                    return;
                }
            }
        }

        var file = new FileInfo(j.Output);
        if (
            !file.Exists
            || file.Length != j.VerifiedSize
            || file.LastWriteTimeUtc.Ticks != j.VerifiedTime
        )
        {
            if (!file.Exists && File.Exists(j.Backup))
                File.Move(j.Backup, j.Output);
            throw new IOException(
                $"Cannot confirm published output: {j.Output}. Check {temp} and {j.Backup}."
            );
        }

        Finish(j, "Completed", attempt);
        try
        {
            if (File.Exists(j.Backup))
                File.Delete(j.Backup);
        }
        catch (IOException e)
        {
            Console.Error.WriteLine($"Warning: Retained backup {j.Backup}: {e.Message}");
        }
    }

    private static Job Verify(Job j, Media source)
    {
        CheckInput(j);
        var output = Probe(j.Temp!);
        if (!output.Types.SequenceEqual(source.Types))
            throw new InvalidDataException("Stream mismatch.");
        if (Math.Abs(output.Duration - source.Duration) > Math.Max(2, source.Duration * .01))
            Console.Error.WriteLine("Warning: Duration mismatch.");
        var file = new FileInfo(j.Temp!);
        if (file.Length == 0)
            throw new InvalidDataException("Empty output.");
        CheckInput(j);
        j = j with { VerifiedSize = file.Length, VerifiedTime = file.LastWriteTimeUtc.Ticks };
        Save(j);
        return j;
    }

    private static int Recover()
    {
        var result = 0;
        foreach (var j in Jobs("state IN ('Running','Finalizing')"))
        {
            if (j.State == "Finalizing")
            {
                try
                {
                    var verified = j.VerifiedSize > 0 ? j : Verify(j, Probe(j.Input));
                    // 以前のプロセスの測定値は復元できないため日時の差で代用しない。
                    Publish(verified, null);
                }
                catch (Exception e) when (e is IOException or InvalidDataException)
                {
                    Console.Error.WriteLine(
                        $"Warning: Recovery requires inspection of {j.Temp}, {j.Output}, {j.Backup}."
                    );
                    Finish(j, "Failed", null, e.Message);
                    result = 1;
                }

                continue;
            }

            Cleanup(j);
            if (Request("remove") == j.Id.ToString())
            {
                Delete(j);
                Exec("DELETE FROM control WHERE key='remove'");
            }
            else
            {
                Save(j with { State = "Interrupted" });
            }
        }

        return result;
    }

    private static int Execute(Job j, string version, int done, ActiveTimer attempt)
    {
        var publishing = false;
        diskFull = false;
        try
        {
            Directory.CreateDirectory(Logs(j.Id));
            using var log = new StreamWriter(LogPath(j, j.Attempt), false) { AutoFlush = true };
            log.WriteLine($"{DateTime.UtcNow:O}\n{version}\n{Serialize(j)}");
            try
            {
                CheckInput(j);
                CheckStop(j);
                if (!j.Overwrite && File.Exists(j.Output))
                {
                    Finish(j, "Skipped", attempt);
                    return 0;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(j.Output)!);
                var source = Probe(j.Input);
                CheckStop(j);
                Encode(j, log, source.Duration, done, attempt);
                Atomic(() =>
                {
                    CheckStop(j);
                    j = j with { State = "Finalizing" };
                    Save(j);
                });
                j = Verify(j, source);
                publishing = true;
                Publish(j, attempt);
                return 0;
            }
            catch (Exception e)
            {
                log.WriteLine(e.Message);
                throw;
            }
            finally
            {
                log.WriteLine($"Elapsed: {Clock(attempt.Elapsed.TotalSeconds)}");
                log.WriteLine($"End: {DateTime.UtcNow:O}");
            }
        }
        catch (OperationCanceledException)
        {
            Cleanup(j);
            if (Request("remove") == j.Id.ToString())
            {
                Atomic(() =>
                {
                    Delete(j);
                    Exec("DELETE FROM control WHERE key='remove'");
                });
                History(j, "Removed", duration: attempt.Elapsed);
                return 0;
            }

            Save(j with { State = "Interrupted" });
            History(j, "Interrupted", duration: attempt.Elapsed);
            return 130;
        }
        catch (Exception e) when (!publishing && e is not SqliteException)
        {
            Cleanup(j);
            if (
                diskFull
                || e is Win32Exception
                || (e.HResult & 65535) is 112 or 39
                || !Directory.Exists(Path.GetPathRoot(j.Output))
            )
            {
                Save(j with { State = "Interrupted", Error = e.Message });
                History(j, "Interrupted", duration: attempt.Elapsed);
                Console.Error.WriteLine(e.Message);
                return 4;
            }

            Finish(j, "Failed", attempt, e.Message);
            return 1;
        }
    }

    private static int Work(int result, ref bool owner)
    {
        BindWorker();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancelled = true;
        };
        var version = Capture("ffmpeg", "-version").Split('\n')[0];
        Capture("ffprobe", "-version");
        result = Math.Max(result, Recover());
        var initial = Jobs(Active);
        if (initial.Count != 0)
            Warn(initial);
        var done = 0;
        while (true)
        {
            if (!Acquire(Gate, 30000))
                return 3;
            Job? next;
            ActiveTimer attempt;
            try
            {
                if (cancelled || Request("stop") is "now" or "after")
                    return 130;
                next = Jobs("state IN ('Pending','Interrupted')", "LIMIT 1").FirstOrDefault();
                if (next == null)
                {
                    Worker.ReleaseMutex();
                    owner = false;
                    return result;
                }

                var temp = Temporary(next);
                attempt = new ActiveTimer();
                next = next with
                {
                    State = "Running",
                    Temp = temp,
                    Backup = temp + ".bak",
                    Attempt = next.Attempt + 1,
                    Started = DateTime.UtcNow,
                    Progress = null,
                    Error = null,
                    VerifiedSize = 0,
                    VerifiedTime = 0
                };
                Save(next);
            }
            finally
            {
                Gate.ReleaseMutex();
            }

            Warn([next]);
            var code = Execute(next, version, done++, attempt);
            if (code > 1)
                return code;
            result = Math.Max(result, code);
        }
    }
}
