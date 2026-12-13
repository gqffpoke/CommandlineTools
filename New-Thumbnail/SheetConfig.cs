using System.Globalization;

namespace New_Thumbnail;

/// <summary>設定ファイルから読み取ったコンタクトシートの設定を表します。</summary>
/// <param name="Columns">コマの列数です。未指定なら <see langword="null"/> です。</param>
/// <param name="Rows">コマの行数です。未指定なら <see langword="null"/> です。</param>
/// <param name="Margin">外周の余白をピクセルで表した値です。</param>
/// <param name="Gap">コマ間の余白をピクセルで表した値です。</param>
/// <param name="Width">余白込みの完成幅をピクセルで表した値です。未指定なら <see langword="null"/> です。</param>
/// <param name="Distance">JPEG XLの画質を指定する距離です。</param>
/// <param name="Jobs">同時に処理する動画数の上限です。</param>
internal readonly record struct SheetConfig(int? Columns, int? Rows, int Margin, int Gap, int? Width, double Distance, int? Jobs = null)
{
    /// <summary>ユーザーのホームフォルダーにある設定ファイルを読み取ります。</summary>
    /// <returns>設定ファイルを反映した設定です。省略された列数、行数、幅は <see langword="null"/> です。</returns>
    /// <remarks>同じ項目が複数回指定された場合は最後の値を使います。</remarks>
    /// <exception cref="ArgumentException">設定ファイルに未知の項目、値の欠落、または数値形式の誤りがあります。</exception>
    /// <exception cref="IOException">設定ファイルの読み取りに失敗しました。</exception>
    /// <exception cref="UnauthorizedAccessException">設定ファイルへのアクセスが拒否されました。</exception>
    internal static SheetConfig Read() => Read(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static SheetConfig Read(string profile)
    {
        var options = new SheetConfig(Columns: null, Rows: null, Margin: 9, Gap: 8, Width: null, Distance: 1);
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

    private static SheetConfig Apply(SheetConfig options, string[] tokens)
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
                "-j" or "--jobs" => options with { Jobs = ParseInteger(option, value), },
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
