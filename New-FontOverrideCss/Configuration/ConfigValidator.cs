namespace New_FontOverrideCss.Configuration;

/// <summary>設定全体の参照と、同じファミリー内で競合する定義を検証する。</summary>
internal static class ConfigValidator
{
    internal static bool TryWeight(string key, out int min, out int max)
    {
        min = max = 0;
        var parts = key.Split('-');
        if (parts.Length > 2 || parts.Any(p => p.Length is 0 or > 4 || p[0] == '0' || !p.All(char.IsAsciiDigit)))
        {
            return false;
        }
        min = int.Parse(parts[0]);
        max = int.Parse(parts[^1]);
        return max <= 1000 && (parts.Length == 1 || min < max);
    }

    internal static void CheckMetadata(string path, string value, List<string> errors)
    {
        if (value.Contains("/*") || value.Contains("*/") ||
            value.Contains("==UserStyle==", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("==/UserStyle==", StringComparison.OrdinalIgnoreCase) ||
            value.IndexOfAny(['\u2028', '\u2029']) >= 0)
        {
            errors.Add($"{path}: コメント境界・改行は使用できません。");
        }
        if (path == "usercss.version")
        {
            var parts = value.Split('.');
            if (parts.Length != 3 || parts.Any(p => p.Length == 0 || !p.All(char.IsAsciiDigit) ||
                (p.Length > 1 && p[0] == '0')))
            {
                errors.Add($"{path}: 先頭ゼロのない整数3つで指定してください（例 1.0.0）。");
            }
        }
        if (path is "usercss.homepageURL" or "usercss.supportURL" or "usercss.updateURL" &&
            (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
             !uri.IsWellFormedOriginalString()))
        {
            errors.Add($"{path}: HTTPまたはHTTPSの絶対URLが必要です。");
        }
    }

    internal static void Validate(FontConfig config, List<string> errors, bool usercss)
    {
        if (config.Groups.Count == 0)
        {
            errors.Add("groups: グループが必要です。");
        }
        if (config.Fonts.Count == 0)
        {
            errors.Add("fonts: フォント定義が必要です。");
        }

        HashSet<string> families = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> groupLabels = new(StringComparer.OrdinalIgnoreCase);
        var used = config.Targets(true).ToHashSet();
        foreach (var group in config.Groups)
        {
            var path = $"groups.{group.Name}";
            // v1の識別子から補う表示名はUserCSS出力時だけ検証する。
            if (usercss || group.Label != null)
            {
                CheckMetadata(path + ".label", group.DisplayName, errors);
                if (!groupLabels.Add(group.DisplayName))
                {
                    errors.Add($"{path}.label: 表示名 '{group.DisplayName}' が重複しています。");
                }
            }
            HashSet<string> labels = new(StringComparer.OrdinalIgnoreCase) { "Disabled" };
            HashSet<string> choices = new(StringComparer.Ordinal);
            int index = -1;
            foreach (var id in group.Choices)
            {
                string item = index < 0 ? path + ".target" : $"{path}.alternatives[{index}]";
                index++;
                if (!choices.Add(id))
                {
                    errors.Add($"{item}: 候補 '{id}' が重複しています。");
                }
                else if (!config.Fonts.TryGetValue(id, out var definition))
                {
                    errors.Add($"{item}: 参照先 '{id}' が未定義です。");
                }
                else if ((usercss || definition.Label != null) && !labels.Add(definition.Label ?? id))
                {
                    errors.Add($"{item}: 表示名 '{definition.Label ?? id}' が重複しています。");
                }
            }
            CheckNames(group.Families, families, path + ".families", errors);
        }

        foreach (var (name, definition) in config.Fonts)
        {
            if (definition.Label != null || (usercss && used.Contains(name)))
            {
                string label = definition.Label ?? name;
                CheckMetadata($"fonts.{name}.label", label, errors);
                if (label.EndsWith('*'))
                {
                    errors.Add($"fonts.{name}.label: 表示名の末尾に * は使用できません。");
                }
            }
            Face? previous = null;
            foreach (var face in definition.Faces)
            {
                var path = $"fonts.{name}.{face.Descriptor}.{face.Weight}";
                CheckNames(face.Sources, new(StringComparer.OrdinalIgnoreCase), path, errors);
                // 開始値でソート済み。包含された区間よりも外側の区間を保持する。
                if (previous?.Style == face.Style && previous.Max >= face.Min)
                {
                    errors.Add($"{path}: 範囲 {previous.Weight} と重複しています。");
                    if (face.Max <= previous.Max)
                    {
                        continue;
                    }
                }
                previous = face;
            }
        }
    }

    private static void CheckNames(List<string> names, HashSet<string> seen, string path, List<string> errors)
    {
        if (names.Count == 0)
        {
            errors.Add($"{path}: 名前が必要です。");
        }
        for (int i = 0; i < names.Count; i++)
        {
            if (!seen.Add(names[i]))
            {
                errors.Add($"{path}[{i}]: '{names[i]}' は重複しています。");
            }
        }
    }
}
