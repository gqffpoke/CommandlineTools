using System.Text.RegularExpressions;
using static Convert_ArchiveToCb7.Infrastructure.Diagnostics;
using static Convert_ArchiveToCb7.Infrastructure.WindowsFileSystem;

namespace Convert_ArchiveToCb7.Images;

/// <summary>cjxlの対応形式をもとに、変換対象と出力名を決めます。</summary>
internal sealed class ImagePlanner
{
    private static readonly (string Format, string[] Extensions)[] ImageFormats =
    [
        ("JXL", [".jxl"]),
        ("JPEG", [".jpg", ".jpeg", ".jpe", ".jfif"]),
        ("PNG", [".png"]),
        ("APNG", [".apng"]),
        ("GIF", [".gif"]),
        ("EXR", [".exr"]),
        ("PPM", [".ppm", ".pgm"]),
        ("PNM", [".pnm"]),
        ("PFM", [".pfm"]),
        ("PAM", [".pam"]),
        ("PGX", [".pgx"]),
        ("PSD", [".psd"]),
    ];

    private static readonly HashSet<string> ImageExtensions = new(
        ImageFormats.SelectMany(format => format.Extensions).Concat(
            [".bmp", ".webp", ".avif", ".tif", ".tiff", ".heic", ".heif", ".ico", ".jp2", ".j2k", ".svg"]),
        WindowsNames);

    private readonly Dictionary<string, ImageMode> modes;

    private ImagePlanner(Dictionary<string, ImageMode> modes) => this.modes = modes;

    /// <summary><c>cjxl --help</c> が列挙する入力形式を、ファイル拡張子と変換方針に対応付けます。</summary>
    internal static ImagePlanner FromHelp(string help)
    {
        const string prefix = "the input can be ";
        var line = help.Split('\n').Select(value => value.Trim())
            .FirstOrDefault(value => value.StartsWith(prefix, StringComparison.Ordinal));
        if (line is null)
        {
            throw new IOException("cjxl --help から入力形式を判定できませんでした。");
        }

        var modes = new Dictionary<string, ImageMode>(WindowsNames);
        foreach (var (format, extensions) in ImageFormats)
        {
            if (!Regex.IsMatch(line, $@"\b{format}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                continue;
            }

            var mode = format switch
            {
                "JXL" => ImageMode.ReencodeJxl,
                "JPEG" => ImageMode.LosslessJpeg,
                _ => ImageMode.Smallest,
            };
            foreach (var extension in extensions)
            {
                modes.Add(extension, mode);
            }
        }

        if (!modes.ContainsKey(".jxl") || !modes.ContainsKey(".jpg"))
        {
            throw new IOException("既存のJPEG XLとJPEGを入力として扱えるcjxlが必要です。");
        }

        return new ImagePlanner(modes);
    }

    /// <summary>展開前に変換対象を選び、JPEG XL候補の出力先を予約します。</summary>
    /// <param name="entries">相対パスとバイト数を対応付けた収録一覧です。フォルダーの値は <c>-1</c> です。</param>
    /// <returns>変換対象の計画です。利用可能な入力形式に該当するファイルがなければ空のリストを返します。</returns>
    /// <remarks>対応外の画像は変換計画から外し、既知の画像拡張子には元のまま収録する旨を出力します。</remarks>
    /// <exception cref="IOException">予定した変換先が既存項目または別の画像の変換先と衝突しています。</exception>
    internal List<ImageJob> Plan(IReadOnlyDictionary<string, long> entries)
    {
        var names = new HashSet<string>(entries.Keys, WindowsNames);
        var plan = new List<ImageJob>();
        foreach (var (path, size) in entries)
        {
            if (size < 0)
            {
                continue;
            }

            var extension = Path.GetExtension(path);
            if (!modes.TryGetValue(extension, out var mode))
            {
                if (ImageExtensions.Contains(extension))
                {
                    Log($"警告 cjxlの対象外として元の画像を収録します。 {path}");
                }
                continue;
            }

            var output = Path.ChangeExtension(path, ".jxl");
            if (!WindowsNames.Equals(path, output) && !names.Add(output))
            {
                throw new IOException($"変換先のパスが衝突しています。 {output}");
            }

            plan.Add(new ImageJob(path, output, mode));
        }
        return plan;
    }
}
