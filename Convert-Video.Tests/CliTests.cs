using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Video.Tests;

/// <summary>専用の一時ディレクトリで実際の CLI と FFmpeg の連携を検証します。</summary>
public sealed class CliTests
{
    /// <summary>テストごとに設定・キュー・入力・出力を隔離します。</summary>
    private sealed class Sandbox : IDisposable
    {
        /// <summary>このテストだけが使う保存先です。</summary>
        internal readonly string Root = Directory.CreateTempSubdirectory("ConvertVideo-").FullName;

        /// <summary>相対パスをテストの作業ディレクトリで解決します。</summary>
        /// <param name="path">相対パスです。</param>
        /// <returns>テスト用の絶対パスです。</returns>
        internal string FilePath(string path) => Path.Combine(Root, path);

        /// <summary>隔離された作業領域を用意し、必要に応じて既定の設定を生成します。</summary>
        /// <param name="initialize">設定ファイルを作成してからテストを開始する場合は true です。</param>
        internal Sandbox(bool initialize = true)
        {
            if (initialize)
                Run(0, "config", "init");
        }

        /// <summary>テスト用の環境変数と作業ディレクトリを設定して起動します。</summary>
        /// <param name="args">CLI に渡す引数です。</param>
        /// <returns>呼び出し元が終了を待つプロセスです。</returns>
        internal Process Start(params string[] args)
        {
            var info = new ProcessStartInfo(
                Environment.GetEnvironmentVariable("VIDEO_TEST_EXE")
                    ?? Path.Combine(AppContext.BaseDirectory, "Convert-Video.exe")
            )
            {
                UseShellExecute = false,
                WorkingDirectory = Root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            info.Environment["CONVERT_VIDEO_HOME"] = Root;
            foreach (var arg in args)
                info.ArgumentList.Add(arg);
            return Process.Start(info)!;
        }

        /// <summary>コマンドが期待した終了コードで終了することを確認します。</summary>
        /// <param name="expected">期待する終了コードです。</param>
        /// <param name="args">CLI に渡す引数です。</param>
        /// <returns>標準出力です。</returns>
        /// <exception cref="InvalidOperationException">実際の終了コードが異なる場合です。</exception>
        internal string Run(int expected, params string[] args) => Run(expected, out _, args);

        /// <summary>終了コードを検証し、標準出力とエラー出力を分けて取得します。</summary>
        /// <param name="expected">期待する終了コードです。</param>
        /// <param name="stderr">コマンドの標準エラー出力です。</param>
        /// <param name="args">CLI に渡す引数です。</param>
        /// <returns>標準出力です。</returns>
        /// <exception cref="InvalidOperationException">終了コードが期待値と異なる場合です。</exception>
        /// <exception cref="TimeoutException">30 秒以内に終了しない場合です。</exception>
        internal string Run(int expected, out string stderr, params string[] args)
        {
            using var p = Start(args);
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(30000))
            {
                p.Kill(true);
                throw new TimeoutException();
            }
            if (p.ExitCode != expected)
                throw new InvalidOperationException(
                    $"{string.Join(' ', args)}: {p.ExitCode}\n{output.Result}\n{error.Result}"
                );
            stderr = error.Result;
            return output.Result;
        }

        /// <summary>短い映像と音声を含む入力動画を生成します。</summary>
        internal void Video()
        {
            var info = new ProcessStartInfo("ffmpeg")
            {
                WorkingDirectory = Root,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (
                var arg in new[]
                {
                    "-v",
                    "error",
                    "-f",
                    "lavfi",
                    "-i",
                    "testsrc2=d=1:s=160x120",
                    "-f",
                    "lavfi",
                    "-i",
                    "sine=d=1",
                    "-c:v",
                    "mpeg4",
                    "-c:a",
                    "aac",
                    "sample.mp4",
                }
            )
                info.ArgumentList.Add(arg);
            using var p = Process.Start(info)!;
            p.WaitForExit();
            if (p.ExitCode != 0)
                throw new InvalidOperationException("Fixture generation failed.");
        }

        /// <inheritdoc/>
        public void Dispose() => Directory.Delete(Root, true);
    }

    /// <summary>親コマンドの各ヘルプで設定操作だけを案内し、ファイルを作成しません。</summary>
    [Test]
    public async Task ConfigHelp()
    {
        using var s = new Sandbox(initialize: false);
        var root = s.Run(0, "-h");
        var help = s.Run(0, "config");
        await Assert.That(root).Contains("Usage: [command]");
        await Assert.That(root).Contains("config init");
        await Assert.That(help).Contains("Usage: config <command>");
        await Assert.That(help).Contains("Commands:");
        await Assert.That(help.Contains("--profile")).IsFalse();
        await Assert.That(s.Run(0, "config", "-h")).IsEqualTo(help);
        await Assert.That(s.Run(0, "config", "--help")).IsEqualTo(help);
        foreach (var name in new[] { "init", "validate", "path" })
        {
            var row = root.Split('\n').Single(line => line.StartsWith($"  config {name} "));
            await Assert.That(help).Contains(row.Replace("  config ", "  ").TrimEnd());
        }
        await Assert.That(Directory.GetFileSystemEntries(s.Root).Length).IsEqualTo(0);
    }

    /// <summary>個別ヘルプでは各操作の説明を表示し、設定の生成や読み込みを行いません。</summary>
    [Test]
    public async Task ConfigCommandHelp()
    {
        using var s = new Sandbox(initialize: false);
        foreach (
            var (name, description) in new[]
            {
                ("init", "Create a sample configuration file"),
                ("validate", "Validate the configuration file"),
                ("path", "Show the configuration file path"),
            }
        )
        {
            var help = s.Run(0, "config", name, "-h");
            await Assert.That(help).Contains($"Usage: config {name} ");
            await Assert.That(help).Contains(description);
            await Assert.That(help.Contains("Commands:")).IsFalse();
        }
        await Assert.That(Directory.GetFileSystemEntries(s.Root).Length).IsEqualTo(0);
    }

    /// <summary>未知の設定操作は標準エラーに診断を出し、引数エラーとして終了します。</summary>
    [Test]
    public async Task UnknownConfigCommand()
    {
        using var s = new Sandbox(initialize: false);
        var output = s.Run(2, out var error, "config", "unknown");
        await Assert.That(output).IsEqualTo("");
        await Assert.That(error).Contains("Unknown config command 'unknown'");
        await Assert.That(Directory.GetFileSystemEntries(s.Root).Length).IsEqualTo(0);
    }

    /// <summary>余分な引数では設定を作成せず、初期化済みのファイルは保護します。</summary>
    [Test]
    public async Task ConfigActions()
    {
        using var s = new Sandbox(initialize: false);
        var path = s.FilePath("config.yaml");
        s.Run(2, "config", "init", "extra");
        s.Run(2, "config", "init", "--", "extra");
        await Assert.That(s.Run(0, "config", "path").Trim()).IsEqualTo(path);
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(s.Run(0, "config", "init").Trim()).IsEqualTo(path);
        File.WriteAllText(path, "profiles: {remux: {video: copy}}");
        s.Run(2, "config", "init");
        await Assert.That(File.ReadAllText(path)).IsEqualTo("profiles: {remux: {video: copy}}");
        await Assert.That(s.Run(0, "config", "validate")).Contains("Configuration valid.");
    }

    /// <summary>入力より前にオプションを指定し、副作用なしで引数を確認できます。</summary>
    [Test]
    public async Task Preview()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.FilePath("空 白.mp4"), "fixture");
        var preview = s.Run(0, "-p", "av1-opus-hq", "-d", "out", "--dry-run", "空 白.mp4");
        await Assert.That(preview).Contains("'-crf' '26'");
        await Assert.That(preview).Contains("'-b:a' '192k'");
        await Assert.That(preview).Contains("'-c:V' 'libsvtav1'");
        await Assert.That(Directory.Exists(s.FilePath("out"))).IsFalse();
        await Assert.That(File.Exists(s.FilePath("queue.db"))).IsFalse();
        s.Run(2, "-o", "out.mp4", "空 白.mp4");
        s.Run(2, "-o", "out.mkv", "-d", "dir", "空 白.mp4");
        s.Run(2, "-d", "dir", "空 白.mp4", "空 白.mp4");
        s.Run(2, "--list", "paths.txt", "-d", "dir");
    }

    /// <summary>位置引数の後のオプションは、キューや出力を作成する前に拒否します。</summary>
    [Test]
    public async Task RejectMisplacedOptions()
    {
        using var s = new Sandbox();
        s.Video();
        s.Run(2, ".", "--dry-run");
        s.Run(2, "sample.mp4", "-p", "av1");
        s.Run(2, "add", "sample.mp4", "other.mp4", "--first");
        s.Run(2, "remove", "42", "--force");
        s.Run(2, "-p", "av1", "add", "sample.mp4");
        s.Run(2, "sample.mp4", "--unknown", "--", "other.mp4");
        await Assert.That(File.Exists(s.FilePath("queue.db"))).IsFalse();
        await Assert.That(File.Exists(s.FilePath("sample.av1.mkv"))).IsFalse();
    }

    /// <summary>区切り以降のパスはオプション名やコマンド名と同じでもそのまま登録します。</summary>
    [Test]
    public async Task LiteralPaths()
    {
        using var s = new Sandbox();
        foreach (var name in new[] { "sample.mp4", "--dry-run", "-movie.mp4", "add" })
            File.WriteAllText(s.FilePath(name), "fixture");
        s.Run(0, "add", "-p", "remux", "--first", "sample.mp4", "--", "--dry-run", "-movie.mp4");
        var jobs = JsonNode.Parse(s.Run(0, "list", "--json"))!.AsArray();
        await Assert.That(jobs.Count).IsEqualTo(3);
        await Assert.That(jobs[1]!["input"]!.ToString()).Contains("--dry-run");
        await Assert.That(s.Run(0, "--dry-run", "--", "add")).Contains("Ready: 1");
        s.Run(0, "remove", "--force", "1", "2", "3");
        await Assert.That(s.Run(0, "list", "--json").Trim()).IsEqualTo("[]");
        await Assert.That(s.Run(0, "add", "--help")).Contains("add [options...] [arguments...]");
    }

    /// <summary>配列形式の置換と循環参照・重複の拒否を検証します。</summary>
    [Test]
    public async Task Config()
    {
        using var s = new Sandbox();
        var yaml = s.FilePath("config.yaml");
        File.WriteAllText(s.FilePath("f.mp4"), "test");
        File.WriteAllText(
            yaml,
            "video:\n  a: {codec: mpeg4, args: {g: 2}}\n  b: {extends: a, args: [-q:v, '3']}"
        );
        var preview = s.Run(0, "--video", "b", "--dry-run", "f.mp4");
        await Assert.That(preview).Contains("'-q:v' '3'");
        await Assert.That(preview.Contains("'-g'")).IsFalse();
        foreach (
            var bad in new[]
            {
                "video: {a: {extends: a}}",
                "video: {a: {}, a: {}}",
                "profiles: {x: {video: missing}}",
                "typo: 1",
                "video: {a: {codec: mpeg4, args: [-i, x]}}",
            }
        )
        {
            File.WriteAllText(yaml, bad);
            s.Run(2, "config", "validate");
        }
    }

    /// <summary>リストの相対パス、探索順、重複、優先登録、削除を検証します。</summary>
    [Test]
    public async Task Queue()
    {
        using var s = new Sandbox();
        Directory.CreateDirectory(s.FilePath("dir/sub"));
        foreach (var path in new[] { "dir/sub/10.mp4", "dir/sub/2.mp4", "priority.mp4" })
            File.WriteAllText(s.FilePath(path), "fixture");
        File.WriteAllText(s.FilePath("dir/paths.txt"), "# comment\n\n\"sub\"\nsub/2.mp4");
        s.Run(0, "add", "--list", "dir/paths.txt");
        s.Run(0, "add", "--first", "priority.mp4");
        var rows = JsonNode.Parse(s.Run(0, "list", "--json"))!.AsArray();
        await Assert.That(rows.Count).IsEqualTo(3);
        await Assert.That(rows[0]!["input"]!.ToString()).Contains("priority");
        await Assert.That(rows[1]!["input"]!.ToString()).Contains("2.mp4");
        s.Run(0, "remove", "1", "2", "3");
        await Assert.That(s.Run(0, "list", "--json").Trim()).IsEqualTo("[]");
    }

    /// <summary>入力変更時は既存の出力を維持し、再試行でも登録条件を保持します。</summary>
    [Test]
    public async Task Modified()
    {
        using var s = new Sandbox();
        File.WriteAllText(s.FilePath("a.mp4"), "original");
        File.WriteAllText(s.FilePath("b.mkv"), "keep");
        s.Run(0, "add", "-o", "b.mkv", "--overwrite", "a.mp4");
        File.AppendAllText(s.FilePath("a.mp4"), "changed");
        s.Run(1, "run");
        s.Run(0, "retry");
        s.Run(1, "resume");
        await Assert.That(s.Run(0, "log", "--attempt", "2", "1")).Contains("changed");
        await Assert.That(s.Run(0, "log", "1")).Contains("Elapsed: ");
        await Assert.That(File.ReadAllText(s.FilePath("b.mkv"))).IsEqualTo("keep");
    }

    /// <summary>設定変更後にも保存済みの AV1 と Opus を使用し、既存出力を置換します。</summary>
    [Test]
    public async Task Snapshot()
    {
        using var s = new Sandbox();
        s.Video();
        File.WriteAllText(s.FilePath("完成 品.mkv"), "old");
        s.Run(0, "add", "-p", "av1-opus", "--overwrite", "-o", "完成 品.mkv", "sample.mp4");
        var yaml = s.FilePath("config.yaml");
        File.WriteAllText(yaml, File.ReadAllText(yaml).Replace("crf: 32", "crf: 39"));
        s.Run(0, "run");
        await Assert.That(s.Run(0, "log", "1")).Contains("'-crf' '32'");
        await Assert.That(s.Run(0, "list", "--all")).Contains("Completed");
        await Assert.That(Directory.GetFiles(s.Root, "*.partial*").Length).IsEqualTo(0);
        s.Run(0, "clean");
        await Assert.That(File.Exists(s.FilePath("完成 品.mkv"))).IsTrue();
    }

    /// <summary>ワーカー強制終了後に一時ファイルを処分し、登録済みの条件で再開します。</summary>
    [Test]
    public async Task KillResume()
    {
        using var s = new Sandbox();
        s.Video();
        File.AppendAllText(
            s.FilePath("config.yaml"),
            "\n  slow: {inputArgs: [-readrate, '0.5']}\n"
        );
        using var worker = s.Start("-p", "slow", "sample.mp4");
        try
        {
            for (int n = 0; n < 100 && !Directory.EnumerateFiles(s.Root, "*.partial").Any(); n++)
                await Task.Delay(50);
            await Assert.That(worker.HasExited).IsFalse();
            s.Run(0, "add", "-p", "remux", "sample.mp4");
            await Assert.That(s.Run(0, "status", "--json")).Contains("Running");
        }
        finally
        {
            if (!worker.HasExited)
                worker.Kill();
            worker.WaitForExit();
        }
        s.Run(0, "resume");
        await Assert.That(s.Run(0, "status", "--json")).Contains("\"completed\":2");
        await Assert.That(Directory.GetFiles(s.Root, "*.partial").Length).IsEqualTo(0);
    }

    /// <summary>出力確定後に中断されたジョブを再変換せずに完了へ復旧します。</summary>
    [Test]
    public async Task Recover()
    {
        using var s = new Sandbox();
        s.Video();
        s.Run(0, "-p", "remux", "sample.mp4");
        using (var db = new SqliteConnection($"Data Source={s.FilePath("queue.db")};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT body FROM jobs";
            var body = JsonNode.Parse((string)cmd.ExecuteScalar()!)!;
            body["state"] = "Finalizing";
            body["started"] = DateTime.UtcNow.AddHours(-10).ToString("O");
            cmd.CommandText = "UPDATE jobs SET state='Finalizing',body=$body";
            cmd.Parameters.AddWithValue("$body", body.ToJsonString());
            cmd.ExecuteNonQuery();
        }
        await Assert.That(s.Run(0, "run")).Contains("N/A");
        await Assert.That(s.Run(0, "list", "--all", "--json")).Contains("\"attempt\":1");
        await Assert.That(s.Run(0, "list", "--all")).Contains("Completed");
    }

    /// <summary>実行中の一時ファイルが現れるまで待ちます。</summary>
    private static async Task WaitForEncoder(Sandbox s, Process worker)
    {
        for (int n = 0; n < 150; n++)
        {
            if (worker.HasExited)
                throw new InvalidOperationException(await worker.StandardError.ReadToEndAsync());
            if (Directory.EnumerateFiles(s.Root, "*.partial").Any())
                return;
            await Task.Delay(40);
        }
        throw new TimeoutException("Encoder did not start.");
    }

    /// <summary>リダイレクトでは端末制御を行わず、成功・失敗の履歴と測定値を残します。</summary>
    [Test]
    public async Task PlainProgress()
    {
        using var s = new Sandbox();
        s.Video();
        const string name = "[red]変換対象[映像]";
        File.Copy(s.FilePath("sample.mp4"), s.FilePath(name + ".mp4"));
        File.AppendAllText(
            s.FilePath("config.yaml"),
            "\n  invalid: {outputArgs: [-invalid_video_option, '1']}\n"
        );
        s.Run(0, "add", "-p", "invalid", "sample.mp4");
        s.Run(0, "add", "-p", "remux", name + ".mp4");
        var output = s.Run(1, out var errors, "run");
        await Assert.That((output + errors).Contains('\u001b')).IsFalse();
        await Assert.That(output).Contains("#1 Failed");
        await Assert.That(output).Contains("log 1");
        await Assert.That(output).Contains("Queue 1/2");
        await Assert.That(output).Contains("#2 Completed  " + name + ".mp4");
        await Assert.That(output).Contains("KiB →");
        await Assert
            .That(output.Split('\n').Count(line => line.Contains("Completed")))
            .IsEqualTo(1);
        await Assert.That(s.Run(0, "log", "1")).Contains("FFmpeg exit:");
    }

    /// <summary>停止予約後の追加は次のワーカーに引き継がれます。</summary>
    [Test]
    public async Task StopAfterCurrent()
    {
        using var s = new Sandbox();
        s.Video();
        File.AppendAllText(
            s.FilePath("config.yaml"),
            "\n  slow: {inputArgs: [-readrate, '0.35']}\n"
        );
        using var worker = s.Start("-p", "slow", "sample.mp4");
        try
        {
            await WaitForEncoder(s, worker);
            s.Run(0, "stop", "--after-current");
            s.Run(0, "-p", "remux", "sample.mp4");
            await Assert.That(worker.WaitForExit(15000)).IsTrue();
            await Assert.That(worker.ExitCode).IsEqualTo(130);
            var history = await worker.StandardOutput.ReadToEndAsync();
            await Assert.That(history).Contains("Queue 0/2");
            await Assert.That(history).Contains("#1 Completed");
            await Assert.That(File.Exists(s.FilePath("sample.slow.mkv"))).IsTrue();
            await Assert.That(s.Run(0, "list")).Contains("Pending");
        }
        finally
        {
            if (!worker.HasExited)
            {
                worker.Kill(true);
                worker.WaitForExit();
            }
        }
    }

    /// <summary>停止したジョブの再開、強制削除、次ジョブへの遷移を確認します。</summary>
    [Test]
    public async Task StopAndRemove()
    {
        using var s = new Sandbox();
        s.Video();
        File.AppendAllText(
            s.FilePath("config.yaml"),
            "\n  slow: {inputArgs: [-readrate, '0.1']}\n"
        );
        using (var worker = s.Start("-p", "slow", "sample.mp4"))
        {
            try
            {
                await WaitForEncoder(s, worker);
                s.Run(0, "stop");
                await Assert.That(worker.WaitForExit(5000)).IsTrue();
                await Assert.That(worker.ExitCode).IsEqualTo(130);
                await Assert
                    .That(await worker.StandardOutput.ReadToEndAsync())
                    .Contains("#1 Interrupted");
                await Assert.That(s.Run(0, "list")).Contains("Interrupted");
                await Assert.That(s.Run(0, "log", "1")).Contains("Elapsed: ");
            }
            finally
            {
                if (!worker.HasExited)
                {
                    worker.Kill(true);
                    worker.WaitForExit();
                }
            }
        }
        using var second = s.Start("resume");
        try
        {
            await WaitForEncoder(s, second);
            s.Run(0, "add", "-p", "remux", "sample.mp4");
            s.Run(2, "remove", "1");
            s.Run(0, "remove", "--force", "1");
            await Assert.That(second.WaitForExit(5000)).IsTrue();
            await Assert.That(await second.StandardOutput.ReadToEndAsync()).Contains("#1 Removed");
            await Assert.That(File.Exists(s.FilePath("sample.remux.mkv"))).IsTrue();
            await Assert.That(File.Exists(s.FilePath("sample.slow.mkv"))).IsFalse();
            await Assert.That(s.Run(0, "list", "--all").Contains("#1")).IsFalse();
        }
        finally
        {
            if (!second.HasExited)
            {
                second.Kill(true);
                second.WaitForExit();
            }
        }
    }

    /// <summary>通常の変換失敗では次のジョブへ進み、出力衝突では上書きを拒否します。</summary>
    [Test]
    public async Task FailureAndOverwrite()
    {
        using var s = new Sandbox();
        s.Video();
        File.WriteAllText(s.FilePath("broken.mp4"), "broken");
        s.Run(1, "-p", "remux", "broken.mp4", "sample.mp4");
        await Assert.That(s.Run(0, "list", "--failed")).Contains("broken.mp4");
        await Assert.That(s.Run(0, "-p", "remux", "sample.mp4")).Contains("Skipped");
        s.Run(0, "add", "-o", "shared.mkv", "sample.mp4");
        s.Run(1, "add", "-o", "shared.mkv", "--overwrite", "broken.mp4");
        s.Run(1, "add", "-p", "remux", "--overwrite", "sample.mp4", "sample.remux.mkv");
        await Assert.That(File.Exists(s.FilePath("sample.remux.mkv"))).IsTrue();
    }
}
