using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace Video;

/// <summary>SQLite トランザクションでジョブと操作要求を共有します。</summary>
internal static partial class Program
{
    private const string Active = "state IN ('Pending','Running','Interrupted','Finalizing')";
    private static readonly string? Home = Environment.GetEnvironmentVariable("CONVERT_VIDEO_HOME");

    private static readonly string Root = Path.GetFullPath(
        Home
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Convert-Video"
        )
    );

    private static readonly string ConfigPath = Path.Combine(
        Home == null
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config",
                "convert-video"
            )
            : Root,
        "config.yaml"
    );

    private static readonly string Key = Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Root.ToUpperInvariant()))
    );

    private static readonly Mutex Gate = new(false, @"Global\ConvertVideo-Gate-" + Key);
    private static readonly Mutex Worker = new(false, @"Global\ConvertVideo-Worker-" + Key);
    private static SqliteConnection db = null!;

    private static SqliteTransaction? transaction;

    private static readonly HashSet<string> Warned = [];

    private static bool Acquire(Mutex mutex, int timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private static bool Busy()
    {
        if (!Acquire(Worker, 0))
            return true;
        Worker.ReleaseMutex();
        return false;
    }

    private static string Serialize(Job job)
    {
        return JsonSerializer.Serialize(job, Data.Default.Job);
    }

    private static string Fingerprint(Plan p)
    {
        return Convert.ToHexString(
            SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(
                    p with
                    {
                        Profile = "",
                        Named = false,
                        Video = "",
                        Audio = ""
                    },
                    Data.Default.Plan
                )
            )
        );
    }

    private static SqliteCommand Query(string sql, params object[] args)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue("$p" + i, args[i]);
        return cmd;
    }

    private static void Atomic(Action action)
    {
        using var tx = db.BeginTransaction();
        transaction = tx;
        try
        {
            action();
            tx.Commit();
        }
        finally
        {
            transaction = null;
        }
    }

    private static void Exec(string sql, params object[] args)
    {
        using var cmd = Query(sql, args);
        cmd.ExecuteNonQuery();
    }

    private static string? Scalar(string sql, params object[] args)
    {
        using var cmd = Query(sql, args);
        return cmd.ExecuteScalar()?.ToString();
    }

    private static void Open(bool dry)
    {
        var file = Path.Combine(Root, "queue.db");
        if (!dry)
            Directory.CreateDirectory(Root);
        var memory = dry && !File.Exists(file);
        db = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = memory ? ":memory:" : file,
                Pooling = false,
                Mode = dry && !memory ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate
            }.ToString()
        );
        db.Open();
        if (!dry || memory)
            Exec(
                """
                CREATE TABLE IF NOT EXISTS jobs(id INTEGER PRIMARY KEY AUTOINCREMENT,state TEXT,priority INTEGER,ord INTEGER,body TEXT);
                CREATE INDEX IF NOT EXISTS queue_sequence ON jobs(ord);
                CREATE INDEX IF NOT EXISTS queue_order ON jobs(state,priority,ord);
                CREATE TABLE IF NOT EXISTS control(key TEXT PRIMARY KEY,value TEXT);
                """
            );
    }

    private static string? Request(string key)
    {
        return Scalar("SELECT value FROM control WHERE key=$p0", key);
    }

    private static void Signal(string key, string value)
    {
        Exec("INSERT OR REPLACE INTO control VALUES($p0,$p1)", key, value);
    }

    private static List<Job> Jobs(string where = "1", string suffix = "")
    {
        using var cmd = Query(
            $"SELECT body FROM jobs WHERE {where} ORDER BY priority,ord {suffix}"
        );
        using var reader = cmd.ExecuteReader();
        var jobs = new List<Job>();
        while (reader.Read())
            jobs.Add(JsonSerializer.Deserialize(reader.GetString(0), Data.Default.Job)!);
        return jobs;
    }

    private static void Save(Job j)
    {
        Exec(
            "UPDATE jobs SET state=$p0,priority=$p1,body=$p2 WHERE id=$p3",
            j.State,
            j.First ? 0
            : j.State == "Interrupted" ? 1
            : 2,
            Serialize(j),
            j.Id
        );
    }

    private static Job Insert(Job job)
    {
        Exec("INSERT INTO jobs DEFAULT VALUES");
        job = job with { Id = long.Parse(Scalar("SELECT last_insert_rowid()")!) };
        Exec("UPDATE jobs SET ord=coalesce((SELECT max(ord)+1 FROM jobs),1) WHERE id=$p0", job.Id);
        Save(job);
        return job;
    }

    private static string Logs(long id)
    {
        return Path.Combine(Root, "logs", id.ToString("D6"));
    }

    private static string LogPath(Job j, int attempt)
    {
        return Path.Combine(Logs(j.Id), $"{attempt:D2}.log");
    }

    private static void Delete(Job job)
    {
        Exec("DELETE FROM jobs WHERE id=$p0", job.Id);
        if (Directory.Exists(Logs(job.Id)))
        {
            foreach (var file in Directory.EnumerateFiles(Logs(job.Id), "*.log"))
                if (int.TryParse(Path.GetFileNameWithoutExtension(file), out _))
                    File.Delete(file);
            if (!Directory.EnumerateFileSystemEntries(Logs(job.Id)).Any())
                Directory.Delete(Logs(job.Id));
        }
    }

    private static void Warn(IEnumerable<Job> jobs)
    {
        try
        {
            LoadConfig();
        }
        catch (Exception e)
        {
            if (Warned.Add(e.Message))
                Console.Error.WriteLine(
                    $"Warning: Cannot compare settings: {e.Message}. Using queued settings."
                );
            return;
        }

        foreach (var group in jobs.GroupBy(j => j.Settings.Profile + j.Hash))
        {
            var plan = group.First().Settings;
            try
            {
                var current = plan.Named
                    ? SelectPlan(plan.Profile)
                    : SelectPlan(null, plan.Video, plan.Audio);
                if (
                    Fingerprint(current) == group.First().Hash
                    || !Warned.Add(group.Key + Fingerprint(current))
                )
                    continue;
                Console.Error.WriteLine(
                    $"Warning: {plan.Profile} changed ({group.Count()} jobs). Using queued settings."
                );
                Console.Error.WriteLine(
                    $"Queued:  {string.Join(' ', plan.Input.Concat(OutputSettings(plan)))}\nCurrent: {string.Join(' ', current.Input.Concat(OutputSettings(current)))}"
                );
            }
            catch (Exception e)
            {
                if (Warned.Add(group.Key))
                    Console.Error.WriteLine($"Warning: {e.Message}. Using queued settings.");
            }
        }
    }

    /// <summary>永続キューの一件と確定処理の復旧情報です。</summary>
    private sealed record Job(
        long Id,
        string State,
        string Input,
        string Output,
        Plan Settings,
        string Hash,
        long Size,
        long Modified,
        bool Overwrite,
        bool First,
        DateTime Queued,
        int Attempt = 0,
        string? Temp = null,
        string? Backup = null,
        string? Error = null,
        DateTime? Started = null,
        DateTime? Finished = null,
        string? Progress = null,
        long VerifiedSize = 0,
        long VerifiedTime = 0
    );

    /// <summary>Native AOT 用の保存形式です。</summary>
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(Job))]
    private partial class Data : JsonSerializerContext
    {
    }
}
