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

    public static FontConfig Parse(byte[] bytes)
    {
        _ = new UTF8Encoding(false, true).GetCharCount(bytes);
        try
        {
            var reader = new ConfigParser(bytes);
            return reader.ReadConfig();
        }
        catch (VYaml.YamlException ex)
        {
            throw new InvalidDataException($"YAMLの解析に失敗しました。{ex.Message}", ex);
        }
    }

    private FontConfig ReadConfig()
    {
        parser.SkipHeader();
        Begin(MappingStart, "$");
        HashSet<string> keys = [];
        while (parser.CurrentEventType != MappingEnd)
        {
            var key = Key(keys, "$");
            switch (key)
            {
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

        ConfigValidator.Validate(config, errors);
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
        return config;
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
            List<string> families = [];
            while (parser.CurrentEventType != MappingEnd)
            {
                var key = Key(keys, path);
                switch (key)
                {
                    case "target": target = Scalar(path + ".target"); break;
                    case "families": families = Names(path + ".families"); break;
                    default: throw Error($"{path}.{key}", "未知の項目です。");
                }
            }
            parser.Read();
            config.Groups.Add(new(name, target, families));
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
            while (parser.CurrentEventType != MappingEnd)
            {
                var key = Key(styles, path);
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
            config.Fonts.Add(name, faces.OrderBy(f => f.Style).ThenBy(f => f.Min).ToList());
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
