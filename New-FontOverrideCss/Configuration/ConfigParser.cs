using System.Text;
using VYaml.Parser;
using static VYaml.Parser.ParseEventType;

namespace New_FontOverrideCss.Configuration;

/// <summary>スキーマを直接読み、キーの重複や未対応のYAML構文を検出する。</summary>
internal ref struct ConfigParser
{
    private YamlParser parser;
    private readonly List<string> errors;
    private readonly FontConfig config;

    private ConfigParser(byte[] bytes)
    {
        parser = YamlParser.FromBytes(bytes);
        errors = [];
        config = new([], new(StringComparer.Ordinal));
    }

    public static FontConfig Parse(byte[] bytes, bool usercss = false)
    {
        _ = new UTF8Encoding(false, true).GetCharCount(bytes);
        try
        {
            var reader = new ConfigParser(bytes);
            return reader.ReadConfig(usercss);
        }
        catch (VYaml.YamlException ex)
        {
            throw new InvalidDataException($"YAMLの解析に失敗しました。{ex.Message}", ex);
        }
    }

    private FontConfig ReadConfig(bool usercss)
    {
        parser.SkipHeader();
        Begin(MappingStart, "$");
        HashSet<string> keys = [];
        while (parser.CurrentEventType != MappingEnd)
        {
            var key = Key(keys, "$");
            switch (key)
            {
                case "usercss": ReadMetadata(); break;
                case "groups": ReadGroups(); break;
                case "fonts": ReadFonts(); break;
                default: throw Error(key, "未知の項目です。");
            }
        }
        parser.ReadWithVerify(MappingEnd);
        parser.ReadWithVerify(DocumentEnd);
        if (parser.CurrentEventType != StreamEnd)
        {
            throw Error("$", "複数のドキュメントは使用できません。");
        }

        ConfigValidator.Validate(config, errors, usercss);
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
        return config;
    }

    private void ReadMetadata()
    {
        Begin(MappingStart, "usercss");
        HashSet<string> keys = [];
        var meta = config.UserCss;
        while (parser.CurrentEventType != MappingEnd)
        {
            string key = Key(keys, "usercss");
            string path = $"usercss.{key}";
            string value = Scalar(path);
            ConfigValidator.CheckMetadata(path, value, errors);
            meta = key switch
            {
                "name" => meta with { Name = value },
                "namespace" => meta with { Namespace = value },
                "version" => meta with { Version = value },
                "description" => meta with { Description = value },
                "author" => meta with { Author = value },
                "homepageURL" => meta with { HomepageUrl = value },
                "supportURL" => meta with { SupportUrl = value },
                "updateURL" => meta with { UpdateUrl = value },
                "license" => meta with { License = value },
                _ => throw Error(path, "未知の項目です。")
            };
        }
        config.UserCss = meta;
        parser.Read();
    }

    private void ReadGroups()
    {
        Begin(MappingStart, "groups");
        HashSet<string> names = [];
        while (parser.CurrentEventType != MappingEnd)
        {
            var name = Key(names, "groups");
            var path = $"groups.{name}";
            Begin(MappingStart, path);
            HashSet<string> keys = [];
            string target = "";
            string? label = null;
            List<string> alternatives = [];
            List<string> families = [];
            while (parser.CurrentEventType != MappingEnd)
            {
                var key = Key(keys, path);
                switch (key)
                {
                    case "target": target = Scalar(path + ".target"); break;
                    case "label": label = Scalar(path + ".label"); break;
                    case "alternatives": alternatives = Names(path + ".alternatives"); break;
                    case "families": families = Names(path + ".families"); break;
                    default: throw Error($"{path}.{key}", "未知の項目です。");
                }
            }
            parser.Read();
            config.Groups.Add(new(name, target, families, label, alternatives));
        }
        parser.Read();
    }

    private void ReadFonts()
    {
        Begin(MappingStart, "fonts");
        HashSet<string> names = [];
        while (parser.CurrentEventType != MappingEnd)
        {
            var name = Key(names, "fonts");
            var path = $"fonts.{name}";
            Begin(MappingStart, path);
            HashSet<string> styles = [];
            List<Face> faces = [];
            string? label = null;
            while (parser.CurrentEventType != MappingEnd)
            {
                var key = Key(styles, path);
                if (key == "label")
                {
                    label = Scalar(path + ".label");
                    continue;
                }
                var style = key switch
                {
                    "normal" => Style.Normal,
                    "italic" => Style.Italic,
                    "oblique" => Style.Oblique,
                    _ => throw Error($"{path}.{key}", "未知のスタイルです。")
                };
                ReadWeights($"{path}.{key}", style, faces);
            }
            if (!styles.Contains("normal"))
            {
                errors.Add($"{path}.normal: 必須です。");
            }
            config.Fonts.Add(name, new(label, faces.OrderBy(f => f.Style).ThenBy(f => f.Min).ToList()));
            parser.Read();
        }
        parser.Read();
    }

    private void ReadWeights(string path, Style style, List<Face> faces)
    {
        Begin(MappingStart, path);
        HashSet<string> weights = [];
        while (parser.CurrentEventType != MappingEnd)
        {
            var location = parser.CurrentEventStart;
            var weight = Key(weights, path);
            var item = $"{path}.{weight}";
            var sources = parser.CurrentEventType == ParseEventType.Scalar
                ? new List<string> { Scalar(item) }
                : Names(item);
            if (ConfigValidator.TryWeight(weight, out int min, out int max))
            {
                faces.Add(new(style, min, max, sources));
            }
            else
            {
                errors.Add($"{item} ({location}): 1～1000の整数または範囲を指定してください（例 400, 100-300）。");
            }
        }
        if (weights.Count == 0)
        {
            errors.Add($"{path}: ウェイトが必要です。");
        }
        parser.Read();
    }

    private List<string> Names(string path)
    {
        Begin(SequenceStart, path);
        List<string> names = [];
        while (parser.CurrentEventType != SequenceEnd)
        {
            names.Add(Scalar($"{path}[{names.Count}]"));
        }
        parser.Read();
        return names;
    }

    private string Key(HashSet<string> keys, string path)
    {
        var location = parser.CurrentEventStart;
        var key = Scalar(path);
        if (key == "<<" || !keys.Add(key))
        {
            throw new InvalidDataException($"{path}.{key} ({location}): マージキーまたは重複キーです。");
        }
        return key;
    }

    private string Scalar(string path)
    {
        Check(ParseEventType.Scalar, path);
        var location = parser.CurrentEventStart;
        if (parser.IsNullScalar())
        {
            throw Error(path, "文字列が必要です。");
        }
        var value = parser.ReadScalarAsString() ?? "";
        if (value.Length == 0 || value.Trim() != value || value.Any(char.IsControl))
        {
            errors.Add($"{path} ({location}): 空文字列・前後の空白・制御文字は使用できません。");
        }
        return value;
    }

    private void Begin(ParseEventType expected, string path)
    {
        Check(expected, path);
        parser.Read();
    }

    private void Check(ParseEventType expected, string path)
    {
        if (parser.TryGetCurrentTag(out _) || parser.TryGetCurrentAnchor(out _) ||
            parser.CurrentEventType == Alias)
        {
            throw Error(path, "タグ・アンカー・エイリアスは使用できません。");
        }
        if (parser.CurrentEventType != expected)
        {
            throw Error(path, $"形式が不正です（期待値 {expected}）。");
        }
    }

    private InvalidDataException Error(string path, string message) =>
        new($"{path} ({parser.CurrentEventStart}): {message}");
}
