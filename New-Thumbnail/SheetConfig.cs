using System.Globalization;

namespace New_Thumbnail;

/// <summary>コンタクトシートの既定値をユーザーの設定ファイルから読み取ります。</summary>
internal static class SheetConfig
{
    /// <summary>組み込みの既定値に、ユーザーのホームフォルダーにある設定を適用します。</summary>
    /// <returns>設定がある項目はその値を使い、残りは組み込みの既定値を使ったオプションです。</returns>
    /// <remarks>同じ項目が複数回指定された場合は最後の値を使います。設定ファイルがなくても処理できます。</remarks>
    /// <exception cref="ArgumentException">設定ファイルに未知の項目、値の欠落、または数値形式の誤りがあります。</exception>
    /// <exception cref="IOException">設定ファイルの読み取りに失敗しました。</exception>
    /// <exception cref="UnauthorizedAccessException">設定ファイルへのアクセスが拒否されました。</exception>
    internal static SheetOptions Read()
    {
        var options = new SheetOptions(6, 6, 9, 8, 2000, 1);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length == 0)
        {
            return options;
        }

        var path = Path.Combine(profile, ".config", "new-thumbnail", "config");
        StreamReader reader;
        try
        {
            reader = File.OpenText(path);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return options;
        }

        using (reader)
        {
            var lineNumber = 0;
            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                var comment = line.IndexOf('#');
                var content = comment < 0 ? line : line[..comment];
                var tokens = content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                try
                {
                    options = Apply(options, tokens);
                }
                catch (FormatException error)
                {
                    throw new ArgumentException($"設定ファイル {path} の {lineNumber} 行目 | {error.Message}", error);
                }
            }
        }

        return options;
    }

    private static SheetOptions Apply(SheetOptions options, string[] tokens)
    {
        for (var index = 0; index < tokens.Length; index++)
        {
            var option = tokens[index];
            string value;
            var equal = option.IndexOf('=');
            if (equal >= 0)
            {
                value = option[(equal + 1)..];
                option = option[..equal];
            }
            else if (index + 1 < tokens.Length)
            {
                value = tokens[++index];
            }
            else
            {
                throw new FormatException($"{option} の値を指定してください。");
            }

            if (value.Length >= 2 && value[0] == value[^1] && value[0] is '"' or '\'')
            {
                value = value[1..^1];
            }

            options = option.ToLowerInvariant() switch
            {
                "-c" or "--columns" => options with { Columns = ParseInteger(option, value), },
                "-r" or "--rows" => options with { Rows = ParseInteger(option, value), },
                "-m" or "--margin" => options with { Margin = ParseInteger(option, value), },
                "-g" or "--gap" => options with { Gap = ParseInteger(option, value), },
                "-w" or "--width" => options with { Width = ParseInteger(option, value), },
                "-d" or "--distance" => options with { Distance = ParseDistance(option, value), },
                _ => throw new FormatException($"設定ファイルで使えない項目です。 {option}"),
            };
        }

        return options;
    }

    private static int ParseInteger(string option, string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new FormatException($"{option} には整数を指定してください。");

    private static double ParseDistance(string option, string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw new FormatException($"{option} には数値を指定してください。");
}
