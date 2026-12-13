using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ConsoleAppFramework;
using Microsoft.Data.Sqlite;

namespace Video;

/// <summary>動画変換とキュー管理のコマンドを実行します。</summary>
internal static partial class Program
{
    private static void Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        ConsoleApp.LogError = m =>
        {
            Console.Error.WriteLine(m);
            Environment.ExitCode = 2;
        };
        ConsoleApp.Log = message => WriteHelp(args, message);
        var app = ConsoleApp.Create();
        app.Add("", Inputs);
        app.Add("add", Inputs);
        app.Add("status", StatusCommand);
        app.Add("list", ListJobs);
        app.Add("log", LogCommand);
        app.Add("remove", RemoveCommand);
        app.Add("retry", RetryCommand);
        app.Add("clean", CleanCommand);
        app.Add("stop", StopCommand);
        app.Add("run", RunCommand);
        app.Add("resume", ResumeCommand);
        app.Add("profiles", ProfilesCommand);
        app.Add("config init", ConfigInitCommand);
        app.Add("config validate", ConfigValidateCommand);
        app.Add("config path", ConfigPathCommand);
        app.Run(args);
    }

    private static void WriteHelp(string[] args, string message)
    {
        // 5.8.1 は中間階層と未知の子コマンドの両方でルートヘルプを出力する。
        // 個別のヘルプやバージョン表示には介入しない。
        if (
            args is ["config", ..]
            && message.StartsWith("Usage: [command]", StringComparison.Ordinal)
        )
        {
            if (args is not (["config"] or ["config", "-h" or "--help"]))
            {
                ConsoleApp.LogError(
                    $"Unknown config command '{args[1]}'. Run 'Convert-Video config -h' for help."
                );
                return;
            }

            Console.WriteLine(
                """
                Usage: config <command> [-h|--help]

                Manage configuration.

                Commands:
                """
            );
            // 生成済みの説明と列揃えを維持し、親コマンドの接頭辞だけを除く。
            const string prefix = "  config ";
            foreach (var line in message.EnumerateLines())
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                    Console.WriteLine($"  {line[prefix.Length..]}");
            return;
        }

        // フレームワーク既定の Usage は可変長引数とオプションを逆順に表示する。
        Console.WriteLine(
            message.Replace("[arguments...] [options...]", "[options...] [arguments...]")
        );
    }

    /// <summary>Queue inputs and start conversion unless using add. Put options before paths. Use -- for literal paths.</summary>
    /// <param name="context">Command name and literal paths after --.</param>
    /// <param name="profile">-p, Named profile.</param>
    /// <param name="video">Video preset.</param>
    /// <param name="audio">Audio preset.</param>
    /// <param name="output">-o, Output file for one source file.</param>
    /// <param name="outputDir">-d, Output directory for one file or directory.</param>
    /// <param name="list">UTF-8 input list.</param>
    /// <param name="noRecursive">Skip subdirectories.</param>
    /// <param name="overwrite">Replace existing output after verification.</param>
    /// <param name="dryRun">Preview without queue changes.</param>
    /// <param name="first">Queue before normal jobs.</param>
    /// <param name="paths">Input files or directories.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int Inputs(
        ConsoleAppContext context,
        string? profile = null,
        string? video = null,
        string? audio = null,
        string? output = null,
        string? outputDir = null,
        string? list = null,
        bool noRecursive = false,
        bool overwrite = false,
        bool dryRun = false,
        bool first = false,
        [Argument] params string[] paths
    ) =>
        ExecuteCommand(
            context,
            paths,
            profile,
            video,
            audio,
            output,
            outputDir,
            list,
            noRecursive,
            overwrite,
            dryRun,
            first
        );

    /// <summary>Show worker status.</summary>
    /// <param name="context">Command context.</param>
    /// <param name="json">Output JSON for list or status.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int StatusCommand(ConsoleAppContext context, bool json = false) =>
        ExecuteCommand(context, [], json: json);

    /// <summary>List jobs.</summary>
    /// <param name="context">Command context.</param>
    /// <param name="json">Output JSON for list or status.</param>
    /// <param name="all">Include completed jobs.</param>
    /// <param name="failed">List failed jobs only.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int ListJobs(
        ConsoleAppContext context,
        bool json = false,
        bool all = false,
        bool failed = false
    ) => ExecuteCommand(context, [], json: json, all: all, failed: failed);

    /// <summary>Show a job log.</summary>
    /// <param name="context">Command context.</param>
    /// <param name="attempt">Log attempt number.</param>
    /// <param name="values">Job IDs.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int LogCommand(
        ConsoleAppContext context,
        int? attempt = null,
        [Argument] params string[] values
    ) => ExecuteCommand(context, values, attempt: attempt);

    /// <summary>Remove jobs.</summary>
    /// <param name="context">Command context.</param>
    /// <param name="force">Cancel a running job on removal.</param>
    /// <param name="values">Job IDs.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int RemoveCommand(
        ConsoleAppContext context,
        bool force = false,
        [Argument] params string[] values
    ) => ExecuteCommand(context, values, force: force);

    /// <summary>Requeue failed jobs.</summary>
    /// <param name="context">Command context.</param>
    /// <param name="values">Job IDs.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int RetryCommand(ConsoleAppContext context, [Argument] params string[] values) =>
        ExecuteCommand(context, values);

    /// <summary>Delete completed and skipped history.</summary>
    /// <param name="context">Command context.</param>
    /// <param name="olderThan">Clean history older than e.g. 30d.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int CleanCommand(ConsoleAppContext context, string? olderThan = null) =>
        ExecuteCommand(context, [], olderThan: olderThan);

    /// <summary>Request worker shutdown.</summary>
    /// <param name="context">Command context.</param>
    /// <param name="afterCurrent">Stop after the current job.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int StopCommand(ConsoleAppContext context, bool afterCurrent = false) =>
        ExecuteCommand(context, [], afterCurrent: afterCurrent);

    /// <summary>Start queued jobs.</summary>
    /// <param name="context">Command context.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int RunCommand(ConsoleAppContext context) => ExecuteCommand(context, []);

    /// <summary>Resume queued jobs.</summary>
    /// <param name="context">Command context.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int ResumeCommand(ConsoleAppContext context) => ExecuteCommand(context, []);

    /// <summary>List profiles.</summary>
    /// <param name="context">Command context.</param>
    /// <returns>コマンドの終了コードです。</returns>
    private static int ProfilesCommand(ConsoleAppContext context) => ExecuteCommand(context, []);

    /// <summary>Create a sample configuration file without overwriting an existing file.</summary>
    /// <param name="context">Command context.</param>
    /// <returns>成功時は 0、引数・設定エラーは 2、環境エラーは 4 です。</returns>
    private static int ConfigInitCommand(ConsoleAppContext context) =>
        RunConfiguration(context, () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            using var file = new FileStream(ConfigPath, FileMode.CreateNew);
            using var sample = typeof(Program).Assembly.GetManifestResourceStream("config.yaml")!;
            sample.CopyTo(file);
            Console.WriteLine(ConfigPath);
        });

    /// <summary>Validate the configuration file and check FFmpeg encoders.</summary>
    /// <param name="context">Command context.</param>
    /// <returns>成功時は 0、引数・設定エラーは 2、環境エラーは 4 です。</returns>
    private static int ConfigValidateCommand(ConsoleAppContext context) =>
        RunConfiguration(context, () =>
        {
            LoadConfig();
            var installed = Capture("ffmpeg", "-hide_banner", "-encoders");
            foreach (string codec in Encoders)
                if (!Regex.IsMatch(installed, @"\s" + Regex.Escape(codec) + @"\s"))
                    throw new InvalidDataException($"Encoder not found: {codec}");
            Console.WriteLine("Configuration valid.");
        });

    /// <summary>Show the configuration file path.</summary>
    /// <param name="context">Command context.</param>
    /// <returns>成功時は 0、引数エラーは 2、環境エラーは 4 です。</returns>
    private static int ConfigPathCommand(ConsoleAppContext context) =>
        RunConfiguration(context, () => Console.WriteLine(ConfigPath));

    private static int RunConfiguration(ConsoleAppContext context, Action action)
    {
        // 5.8.1 は引数を取らないコマンドの余分な位置引数を無視する。
        if (!context.CommandArguments.IsEmpty || !context.EscapedArguments.IsEmpty)
        {
            ConsoleApp.LogError($"'{context.CommandName}' does not accept arguments.");
            return 2;
        }
        try
        {
            action();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Error: {e.Message}");
            return e is System.ComponentModel.Win32Exception or UnauthorizedAccessException ? 4 : 2;
        }
    }

    private static int ExecuteCommand(
        ConsoleAppContext context,
        string[] paths,
        string? profile = null,
        string? video = null,
        string? audio = null,
        string? output = null,
        string? outputDir = null,
        string? list = null,
        bool noRecursive = false,
        bool overwrite = false,
        bool dryRun = false,
        bool first = false,
        bool json = false,
        bool all = false,
        bool failed = false,
        bool force = false,
        bool afterCurrent = false,
        string? olderThan = null,
        int? attempt = null
    )
    {
        bool locked = false,
            owner = false;
        try
        {
            if (paths.Any(path => path.StartsWith('-')))
                throw new InvalidDataException(
                    "Place options before positional arguments. Use -- before literal paths starting with '-'."
                );
            string cmd = context.CommandName;
            if (
                cmd.Length == 0
                && paths.FirstOrDefault()
                    is "add"
                        or "status"
                        or "list"
                        or "log"
                        or "remove"
                        or "retry"
                        or "clean"
                        or "stop"
                        or "run"
                        or "resume"
                        or "profiles"
                        or "config"
            )
                throw new InvalidDataException(
                    "Place the command before options. Use -- for a literal path."
                );
            paths = [.. paths, .. context.EscapedArguments];
            if (cmd.Length == 0)
                cmd = paths.Length == 0 && list == null ? "status" : "convert";
            bool input = cmd is "convert" or "add";
            if (
                !input
                    && (
                        profile != null
                        || video != null
                        || audio != null
                        || output != null
                        || outputDir != null
                        || list != null
                        || noRecursive
                        || overwrite
                        || dryRun
                        || first
                    )
                || json && cmd is not ("status" or "list")
                || (all || failed) && cmd != "list"
                || all && failed
                || force && cmd != "remove"
                || afterCurrent && cmd != "stop"
                || olderThan != null && cmd != "clean"
                || attempt != null && cmd != "log"
                || !input && paths.Length != 0 && cmd is not ("log" or "remove" or "retry")
            )
                throw new InvalidDataException("Invalid command arguments.");
            if (cmd == "profiles")
            {
                LoadConfig();
                foreach (var entry in config["profiles"]!.AsObject())
                {
                    var p = SelectPlan(entry.Key);
                    Console.WriteLine($"{p.Profile}: {p.Video} / {p.Audio} / {p.Ext}");
                }
                return 0;
            }
            if (input)
                LoadConfig();
            if (!(locked = Acquire(Gate, 30000)))
                return 3;
            Open(dryRun);
            bool busy = Busy();
            if (cmd is "status" or "list")
                return Display(cmd, busy, json, all, failed);
            if (!input && cmd is not ("run" or "resume"))
                return Manage(cmd, paths, force, afterCurrent, olderThan, attempt, busy);
            int result = 0;
            if (input)
            {
                var plan = SelectPlan(profile, video, audio);
                result = Register(
                    paths,
                    list,
                    output,
                    outputDir,
                    plan,
                    !noRecursive,
                    overwrite,
                    first,
                    dryRun,
                    out var added
                );
                if (cmd == "add" || dryRun || added == 0)
                    return result;
            }
            if (busy || !(owner = Acquire(Worker, 0)))
            {
                Console.WriteLine("A worker is already running.");
                return result;
            }
            Exec("DELETE FROM control WHERE key!='remove'");
            Signal("worker", Environment.ProcessId.ToString());
            Gate.ReleaseMutex();
            locked = false;
            return Work(result, ref owner);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Error: {e.Message}");
            return e is SqliteException ? 3
                : e is System.ComponentModel.Win32Exception or UnauthorizedAccessException ? 4
                : owner ? 4
                : 2;
        }
        finally
        {
            db?.Dispose();
            if (owner)
                Worker.ReleaseMutex();
            if (locked)
                Gate.ReleaseMutex();
        }
    }

    private static int Display(string cmd, bool busy, bool json, bool all, bool failed)
    {
        var jobs = Jobs();
        var active = jobs.Where(x =>
                x.State is "Pending" or "Interrupted" or "Running" or "Finalizing"
            )
            .ToList();
        if (active.Count != 0)
            Warn(active);
        var running = active.Find(x => x.State is "Running" or "Finalizing");
        if (cmd == "status")
        {
            var status = new JsonObject
            {
                ["worker"] = busy ? "Running" : "Stopped",
                ["pid"] = busy ? Request("worker") : null,
                ["stop"] = busy ? Request("stop") : null,
                ["current"] = running == null ? null : JsonNode.Parse(Serialize(running)),
            };
            foreach (var g in jobs.GroupBy(j => j.State))
                status[g.Key.ToLowerInvariant()] = g.Count();
            if (json)
                Console.WriteLine(status.ToJsonString());
            else
            {
                Console.WriteLine(
                    $"Worker: {status["worker"]} {status["pid"]} Stop request: {status["stop"] ?? "none"}"
                );
                Console.WriteLine(
                    string.Join(
                        "  ",
                        jobs.GroupBy(j => j.State).Select(g => $"{g.Key}: {g.Count()}")
                    )
                );
                if (running != null)
                    Console.WriteLine($"#{running.Id} {running.Input} {running.Progress}");
                if (!busy)
                    Console.WriteLine("Use Convert-Video run to start queued jobs.");
            }
        }
        else
        {
            var rows = jobs.Where(j =>
                failed ? j.State == "Failed" : all || j.State is not ("Skipped" or "Completed")
            );
            if (json)
                Console.WriteLine(
                    "["
                        + string.Join(
                            ",",
                            rows.Select(j =>
                            {
                                var row = JsonNode.Parse(Serialize(j))!;
                                row["profile"] = j.Settings.Profile;
                                return row.ToJsonString();
                            })
                        )
                        + "]"
                );
            else
                foreach (var j in rows)
                    Console.WriteLine(
                        $"#{j.Id} {j.State} {j.Settings.Profile} {j.Input} -> {j.Output} {j.Error}"
                    );
        }
        return 0;
    }

    private static int Manage(
        string cmd,
        string[] args,
        bool force,
        bool after,
        string? age,
        int? attempt,
        bool busy
    )
    {
        if (cmd == "stop")
        {
            if (busy && (!after || Request("stop") != "now"))
                Signal("stop", after ? "after" : "now");
            Console.WriteLine(busy ? "Stop requested." : "Worker stopped.");
            return 0;
        }
        if (cmd == "clean")
        {
            var cutoff = DateTime.UtcNow;
            if (age != null)
            {
                if (!Regex.IsMatch(age, @"^\d+d$"))
                    throw new InvalidDataException("Expected a duration such as 30d.");
                cutoff = cutoff.AddDays(-int.Parse(age[..^1]));
            }
            foreach (
                var job in Jobs("state IN ('Completed','Skipped')").Where(j => j.Finished <= cutoff)
            )
                Delete(job);
            return 0;
        }
        var ids = args.Select(long.Parse).ToHashSet();
        if (cmd != "retry" && ids.Count == 0 || cmd == "log" && ids.Count != 1)
            throw new InvalidDataException("Expected job ID.");
        Atomic(() =>
        {
            var jobs = Jobs();
            if (ids.Except(jobs.Select(j => j.Id)).Any())
                throw new InvalidDataException("Unknown job ID.");
            foreach (
                var j in jobs.Where(j => ids.Count == 0 ? j.State == "Failed" : ids.Contains(j.Id))
                    .ToArray()
            )
            {
                if (cmd == "log")
                {
                    Console.Write(File.ReadAllText(LogPath(j, attempt ?? j.Attempt)));
                    continue;
                }
                if (cmd == "retry")
                {
                    if (
                        j.State != "Failed"
                        || Conflict(
                            j,
                            jobs.Where(x =>
                                x.State is "Pending" or "Running" or "Interrupted" or "Finalizing"
                            )
                        ) != null
                    )
                        throw new InvalidDataException($"Cannot retry #{j.Id}.");
                    Save(
                        j with
                        {
                            State = "Pending",
                            First = false,
                            Error = null,
                            Finished = null,
                            Progress = null,
                        }
                    );
                    Exec("UPDATE jobs SET ord=(SELECT max(ord)+1 FROM jobs) WHERE id=$p0", j.Id);
                    jobs[jobs.IndexOf(j)] = j with { State = "Pending" };
                }
                else if (j.State == "Running" && force)
                    Signal("remove", j.Id.ToString());
                else if (j.State is "Running" or "Finalizing")
                    throw new InvalidDataException($"Cannot remove {j.State} job.");
                else
                    Delete(j);
            }
        });
        return 0;
    }
}
