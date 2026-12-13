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

    internal static void Validate(FontConfig config, List<string> errors)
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
        foreach (var group in config.Groups)
        {
            var path = $"groups.{group.Name}";
            if (!config.Fonts.ContainsKey(group.Target))
            {
                errors.Add($"{path}.target: 参照先 '{group.Target}' が未定義です。");
            }
            CheckNames(group.Families, families, path + ".families", errors);
        }

        foreach (var (name, faces) in config.Fonts)
        {
            Face? previous = null;
            foreach (var face in faces)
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
