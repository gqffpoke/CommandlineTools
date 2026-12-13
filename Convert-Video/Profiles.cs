using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VYaml.Parser;

namespace Video;

/// <summary>設定を解決し、再開可能な変換条件を作成します。</summary>
internal static partial class Program
{
    private const string Template = "{name}.{profile}.{ext}";

    private static readonly Dictionary<string, string> Formats = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["mkv"] = "matroska",
        ["mp4"] = "mp4",
        ["webm"] = "webm",
        ["mov"] = "mov",
        ["avi"] = "avi",
        ["ts"] = "mpegts",
        ["m4v"] = "mp4"
    };

    private static JsonObject config = new();
    private static readonly HashSet<string> Encoders = [];

    private static JsonNode? ReadNode(ref YamlParser p, int depth = 0)
    {
        if (depth > 32)
            throw new InvalidDataException("Too many YAML levels.");
        switch (p.CurrentEventType)
        {
            case ParseEventType.MappingStart:
                var obj = new JsonObject();
                p.Read();
                while (p.CurrentEventType != ParseEventType.MappingEnd)
                {
                    var key = p.ReadScalarAsString()
                              ?? throw new InvalidDataException("Missing key.");
                    if (obj.ContainsKey(key))
                        throw new InvalidDataException($"Duplicate key: {key}");
                    obj.Add(key, ReadNode(ref p, depth + 1));
                }

                p.Read();
                return obj;
            case ParseEventType.SequenceStart:
                var list = new JsonArray();
                p.Read();
                while (p.CurrentEventType != ParseEventType.SequenceEnd)
                    list.Add(ReadNode(ref p, depth + 1));
                p.Read();
                return list;
            case ParseEventType.Scalar:
                if (p.IsNullScalar())
                {
                    p.Read();
                    return null;
                }

                return JsonValue.Create(p.ReadScalarAsString());
            default:
                throw new InvalidDataException($"Unexpected YAML event: {p.CurrentEventType}");
        }
    }

    private static void Keys(JsonObject obj, params string[] allowed)
    {
        foreach (var (k, v) in obj)
            if (
                !allowed.Contains(k)
                || v == null
                || (
                    k
                        is not (
                        "video"
                        or "audio"
                        or "profiles"
                        or "args"
                        or "output"
                        or "inputArgs"
                        or "outputArgs"
                        )
                    && v is not JsonValue
                )
            )
                throw new InvalidDataException($"Unknown or invalid key: {k}");
    }

    private static string Name(string group, string? name)
    {
        if (group != "profiles" && string.Equals(name, "copy", StringComparison.OrdinalIgnoreCase))
            return "copy";
        return config[group]!
                   .AsObject()
                   .Select(x => x.Key)
                   .FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidDataException($"Unknown {group} entry: {name ?? "(none)"}");
    }

    private static JsonObject Resolve(string group, string name)
    {
        var chain = new Stack<JsonObject>();
        var seen = new HashSet<string>();
        while (true)
        {
            if (!seen.Add(name))
                throw new InvalidDataException($"Circular reference: {name}");
            var item = config[group]![name]?.AsObject()
                       ?? throw new InvalidDataException($"Missing settings: {name}");
            chain.Push(item);
            if (item["extends"] is not JsonNode parent)
                break;
            name = Name(group, parent.GetValue<string>());
        }

        var result = new JsonObject();
        foreach (var item in chain)
            foreach (var (key, value) in item)
                if (key == "args" && value is JsonObject map)
                {
                    var merged = result[key] as JsonObject;
                    if (merged == null)
                        result[key] = merged = new JsonObject();
                    foreach (var (k, v) in map)
                        if (v == null)
                            merged.Remove(k);
                        else
                            merged[k] = v.DeepClone();
                }
                else
                {
                    result[key] = value?.DeepClone();
                }

        return result;
    }

    private static string[] Options(JsonNode? node, bool mapping = false)
    {
        var tokens = new List<string>();
        if (node is JsonObject map && mapping)
            foreach (var (k, v) in map)
            {
                if (!Regex.IsMatch(k, @"^[a-zA-Z0-9_][\w.:+-]*$"))
                    throw new InvalidDataException($"Invalid option: {k}");
                tokens.Add("-" + k);
                tokens.Add(v!.GetValue<string>());
            }
        else if (node != null)
            tokens.AddRange(node.AsArray().Select(x => x!.GetValue<string>()));

        foreach (var t in tokens)
            if (
                Regex.IsMatch(
                    t,
                    @"^--?(i|map|c|codec|vcodec|acodec|f|y|n|progress|stdin|nostdin|stats|nostats|vn|an|sn|dn|passlogfile|report|attach|dump_attachment|filter_complex|loglevel|v|h|help|version)(:|=|$)"
                )
                || t == "-"
            )
                throw new InvalidDataException($"Reserved option: {t}");
        return tokens.ToArray();
    }

    private static string[] StreamArgs(string group, string name)
    {
        if (name == "copy")
            return [];
        var settings = Resolve(group, name);
        var codec = settings["codec"]?.GetValue<string>() ?? "";
        if (!Regex.IsMatch(codec, @"^[A-Za-z0-9_]+$"))
            throw new InvalidDataException($"Invalid codec: {name}");
        if (codec != "copy")
            Encoders.Add(codec);
        return [group == "video" ? "-c:V" : "-c:a", codec, .. Options(settings["args"], true)];
    }

    private static Plan SelectPlan(string? profile, string? video = null, string? audio = null)
    {
        var named = video == null && audio == null;
        if (!named && profile != null)
            throw new InvalidDataException("Use either --profile or individual streams.");
        if (named)
            profile = Name("profiles", profile ?? config["defaultProfile"]?.GetValue<string>());
        var settings = named ? Resolve("profiles", profile!) : new JsonObject();
        video = Name("video", video ?? settings["video"]?.GetValue<string>() ?? "copy");
        audio = Name("audio", audio ?? settings["audio"]?.GetValue<string>() ?? "copy");
        var ext = settings["container"]?.GetValue<string>().ToLowerInvariant() ?? "mkv";
        if (!Formats.ContainsKey(ext))
            throw new InvalidDataException($"Unsupported container: {ext}");
        return new Plan(
            profile ?? $"{video}-{audio}",
            named,
            video,
            audio,
            ext,
            Options(settings["inputArgs"]),
            StreamArgs("video", video),
            StreamArgs("audio", audio),
            Options(settings["outputArgs"])
        );
    }

    private static string Filename(string source, Plan plan)
    {
        var template = config["output"]?["filename"]?.GetValue<string>() ?? Template;
        var result = Regex.Replace(template, @"\{([^{}]+)\}", m =>
            m.Groups[1].Value switch
            {
                "name" => Path.GetFileNameWithoutExtension(source),
                "sourceExt" => Path.GetExtension(source).TrimStart('.'),
                "profile" => plan.Profile,
                "video" => plan.Video,
                "audio" => plan.Audio,
                "ext" => plan.Ext,
                _ => throw new InvalidDataException($"Unknown placeholder: {m.Value}")
            }
        );
        if (
            result.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !result.EndsWith("." + plan.Ext, StringComparison.OrdinalIgnoreCase)
        )
            throw new InvalidDataException($"Invalid output name or extension: {result}");
        return result;
    }

    private static void LoadConfig()
    {
        var parser = YamlParser.FromBytes(File.ReadAllBytes(ConfigPath));
        parser.SkipHeader();
        config = ReadNode(ref parser)!.AsObject();
        parser.ReadWithVerify(ParseEventType.DocumentEnd);
        if (parser.CurrentEventType != ParseEventType.StreamEnd)
            throw new InvalidDataException("Expected one YAML document.");
        Keys(config, "defaultProfile", "output", "profiles", "video", "audio");
        if (config["output"] is JsonNode output)
            Keys(output.AsObject(), "filename");
        Encoders.Clear();
        foreach (var group in new[] { "video", "audio", "profiles" })
        {
            config[group] ??= new JsonObject();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, item) in config[group]!.AsObject())
            {
                if (
                    !Regex.IsMatch(name, @"^[A-Za-z0-9_][A-Za-z0-9_.-]*$")
                    || !names.Add(name)
                    || (
                        group != "profiles"
                        && name.Equals("copy", StringComparison.OrdinalIgnoreCase)
                    )
                )
                    throw new InvalidDataException($"Invalid or duplicate name: {name}");
                if (group == "profiles")
                {
                    Keys(
                        item!.AsObject(),
                        "extends",
                        "video",
                        "audio",
                        "container",
                        "inputArgs",
                        "outputArgs"
                    );
                    Filename("example.mp4", SelectPlan(name));
                }
                else
                {
                    Keys(item!.AsObject(), "extends", "codec", "args");
                    StreamArgs(group, name);
                }
            }
        }

        if (config.ContainsKey("defaultProfile"))
            SelectPlan(null);
    }

    /// <summary>登録時の解決済み引数を元設定の名前とともに保持します。</summary>
    private sealed record Plan(
        string Profile,
        bool Named,
        string Video,
        string Audio,
        string Ext,
        string[] Input,
        string[] VideoArgs,
        string[] AudioArgs,
        string[] Output
    );
}
