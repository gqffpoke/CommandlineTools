using System.Text;
using System.Text.RegularExpressions;

namespace Video;

/// <summary>入力を列挙し、出力競合を検査して登録します。</summary>
internal static partial class Program
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    private static readonly HashSet<string> Extensions = new(
        ".mp4 .mkv .avi .mov .wmv .webm .m4v .ts .m2ts .mts .mpg .mpeg .flv".Split(' '),
        Paths
    );

    private static string? Conflict(Job j, IEnumerable<Job> jobs)
    {
        foreach (var x in jobs)
        {
            if (Paths.Equals(x.Output, j.Output))
                return Paths.Equals(j.Input, x.Input) && x.Hash == j.Hash
                    ? "Duplicate"
                    : "Output conflict";
            if (Paths.Equals(x.Output, j.Input) || Paths.Equals(j.Output, x.Input))
                return "Input conflict";
        }

        return null;
    }

    private static int Register(
        string[] paths,
        string? list,
        string? output,
        string? dir,
        Plan plan,
        bool recursive,
        bool overwrite,
        bool first,
        bool dry,
        out int added
    )
    {
        if (list != null)
        {
            if (paths.Length != 0 || dir != null || output != null)
                throw new InvalidDataException("--list cannot be combined with paths, -o or -d.");
            paths = File.ReadAllLines(list, new UTF8Encoding(false, true))
                .Select(l => l.Trim())
                .Where(l => l.Length != 0 && !l.StartsWith('#'))
                .Select(l =>
                    Path.GetFullPath(l.Trim('"'), Path.GetDirectoryName(Path.GetFullPath(list))!)
                )
                .ToArray();
        }

        if (
            paths.Length == 0
            || (output != null
                && (
                    dir != null
                    || paths.Length != 1
                    || Directory.Exists(paths[0])
                    || Directory.Exists(output)
                    || !Paths.Equals(Path.GetExtension(output), "." + plan.Ext)
                ))
            || (dir != null && (paths.Length != 1 || File.Exists(dir)))
        )
            throw new InvalidDataException(
                $"Check input count and output path. Expected one file for -o (.{plan.Ext}), one file or folder for -d."
            );
        var candidates = new List<Job>();
        var hash = Fingerprint(plan);
        int errors = 0,
            ready = 0,
            skipped = 0,
            conflicts = 0;

        void Error(string message)
        {
            Console.Error.WriteLine("Error: " + message);
            errors++;
        }

        void Add(string path, string relative)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    Error($"Source not found: {path}");
                    return;
                }

                var destination = Path.GetFullPath(
                    output
                    ?? Path.Combine(
                        dir ?? info.DirectoryName!,
                        dir == null ? "" : relative,
                        Filename(path, plan)
                    )
                );
                if (Paths.Equals(destination, path) || Directory.Exists(destination))
                {
                    Error($"Invalid destination: {destination}");
                    return;
                }

                candidates.Add(
                    new Job(
                        0,
                        "Pending",
                        path,
                        destination,
                        plan,
                        hash,
                        info.Length,
                        info.LastWriteTimeUtc.Ticks,
                        overwrite,
                        first,
                        DateTime.UtcNow
                    )
                );
            }
            catch (Exception e)
            {
                Error(e.Message);
            }
        }

        foreach (var raw in paths)
            try
            {
                var path = Path.GetFullPath(raw);
                if (!Directory.Exists(path))
                {
                    Add(path, "");
                    continue;
                }

                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = recursive,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    IgnoreInaccessible = false
                };
                foreach (
                    var file in Directory
                        .EnumerateFiles(path, "*", options)
                        .Where(f => Extensions.Contains(Path.GetExtension(f)))
                        .OrderBy(
                            f => Regex.Replace(f, @"[0-9]+", m => m.Value.PadLeft(24, '0')),
                            Paths
                        )
                )
                    Add(file, Path.GetDirectoryName(Path.GetRelativePath(path, file)) ?? "");
            }
            catch (Exception e)
            {
                Error($"{raw}: {e.Message}");
            }

        void Enqueue()
        {
            var active = Jobs(Active);
            var sources = candidates.Select(j => j.Input).ToHashSet(Paths);
            foreach (var j in candidates)
            {
                var reason = Conflict(j, active);
                if (reason == "Duplicate")
                {
                    Console.WriteLine($"Duplicate: {j.Input}");
                    skipped++;
                    continue;
                }

                if (!overwrite && File.Exists(j.Output))
                {
                    if (dry)
                        Console.WriteLine($"Skipped: {j.Output}");
                    else
                        History(
                            Insert(j with { State = "Skipped", Finished = DateTime.UtcNow }),
                            "Skipped"
                        );
                    skipped++;
                    continue;
                }

                if (reason != null || sources.Contains(j.Output))
                {
                    conflicts++;
                    Error($"Conflict: {j.Input} -> {j.Output}");
                    continue;
                }

                if (dry)
                    Console.WriteLine(
                        $"{j.Input} -> {j.Output}\n{Command(Arguments(j with { Temp = Temporary(j) }))}"
                    );
                else
                    Console.WriteLine($"Queued #{Insert(j).Id}: {j.Input}");
                active.Add(j);
                ready++;
            }
        }

        if (dry)
            Enqueue();
        else
            Atomic(Enqueue);
        Console.WriteLine(
            $"Ready: {ready}  Skipped: {skipped}  Conflicts: {conflicts}  Errors: {errors - conflicts}"
        );
        added = ready;
        return errors > 0 ? 1 : 0;
    }
}
