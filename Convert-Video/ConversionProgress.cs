using System.Globalization;

namespace Video;

/// <summary>FFmpeg の進捗レコードを端末や DB に依存せずに解釈します。</summary>
internal static partial class Program
{
    private static string Percent(double? ratio)
    {
        return ratio is double n ? $"{100 * n:F1}%" : "N/A";
    }

    private static string Clock(double? seconds)
    {
        if (seconds is not >= 0 or >= 1e12)
            return "N/A";
        var value = (long)seconds.Value;
        return $"{value / 3600:00}:{value / 60 % 60:00}:{value % 60:00}";
    }

    private static string FileSize(long? bytes)
    {
        return bytes switch
        {
            null => "N/A",
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{bytes / 1024d:F1} KiB",
            < 1024 * 1024 * 1024 => $"{bytes / 1048576d:F1} MiB",
            _ => $"{bytes / 1073741824d:F2} GiB"
        };
    }

    /// <summary>直近の完全な進捗レコードです。未取得の項目は null として保持します。</summary>
    private sealed record EncodeSample(
        double? Position = null,
        double? Speed = null,
        double? Fps = null,
        long? Bytes = null
    )
    {
        /// <summary>マイクロ秒を秒に変換し、欠損値と数値のゼロを区別します。</summary>
        /// <param name="fields">progress 行までのキーと値です。</param>
        /// <returns>当該レコードだけから作った測定値です。</returns>
        internal static EncodeSample Parse(Dictionary<string, string> fields)
        {
            double? Number(string key)
            {
                return double.TryParse(
                           fields.GetValueOrDefault(key)?.TrimEnd('x'),
                           NumberStyles.Float,
                           CultureInfo.InvariantCulture,
                           out var value
                       )
                       && double.IsFinite(value)
                       && value >= 0
                    ? value
                    : null;
            }

            return new EncodeSample(
                Number("out_time_us") / 1_000_000,
                Number("speed"),
                Number("fps"),
                long.TryParse(
                    fields.GetValueOrDefault("total_size"),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var bytes
                )
                && bytes >= 0
                    ? bytes
                    : null
            );
        }
    }

    /// <summary>現在のジョブとキューの進捗を同じ時点の値で表します。</summary>
    private sealed record Snapshot(
        int Done,
        int Total,
        double Duration,
        TimeSpan Elapsed,
        EncodeSample Sample
    )
    {
        /// <summary>再生時間に対する進捗率です。再生時間が不明なら null です。</summary>
        internal double? Fraction =>
            Duration > 0 && Sample.Position is double position
                ? Math.Clamp(position / Duration, 0, 1)
                : null;

        /// <summary>現在の処理速度から残り時間を推定します。</summary>
        internal string Eta =>
            Sample.Speed is > 0 && Sample.Position is double position && Duration > 0
                ? Clock(Math.Max(0, Duration - position) / Sample.Speed.Value)
                : "N/A";

        /// <summary>処理速度の倍率です。</summary>
        internal string Speed => Sample.Speed is double speed ? $"{speed:F2}x" : "N/A";

        /// <summary>毎秒の処理フレーム数です。</summary>
        internal string Fps => Sample.Fps?.ToString("F2") ?? "N/A";

        /// <summary>status とリダイレクト用の制御文字を含まない進捗行を返します。</summary>
        /// <returns>キュー件数、処理秒数、速度、サイズ、経過時間、残り時間です。</returns>
        internal string Summary()
        {
            var position = Sample.Position?.ToString("F1") ?? "N/A";
            var duration = Duration > 0 ? Duration.ToString("F1") : "N/A";
            return
                $"Queue {Done}/{Total} | {Percent(Fraction)} {position}/{duration}s | {Speed} {Fps} fps | {FileSize(Sample.Bytes)} | Elapsed {Clock(Elapsed.TotalSeconds)} ETA {Eta}";
        }
    }
}