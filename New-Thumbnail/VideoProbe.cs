using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using New_Thumbnail.Infrastructure;

namespace New_Thumbnail;

/// <summary>シークとコンタクトシートの寸法計算に必要な動画情報です。</summary>
/// <param name="StreamIndex">FFmpegの入力内でのストリーム番号です。</param>
/// <param name="Start">コンテナーの開始時刻を基準にした映像の開始位置です。単位は秒です。</param>
/// <param name="Duration">映像区間の長さです。単位は秒です。</param>
/// <param name="AspectRatio">画素の縦横比と回転を反映した表示幅と表示高さの比です。</param>
internal readonly record struct VideoInfo(int StreamIndex, double Start, double Duration, double AspectRatio);

/// <summary>ffprobeの出力から動画ストリームと表示区間を読み取ります。</summary>
internal static class VideoProbe
{
    /// <summary>既定の動画ストリーム、または先頭の動画ストリームのメタデータを取得します。</summary>
    /// <param name="ffprobe">ffprobeの実行ファイルの絶対パスです。</param>
    /// <param name="source">元動画の絶対パスです。</param>
    /// <param name="token">ffprobeを中断するためのトークンです。</param>
    /// <returns>動画のシーク範囲と表示比です。</returns>
    /// <exception cref="InvalidDataException">動画ストリームや有効な長さ、寸法、画素比を取得できません。</exception>
    /// <exception cref="IOException">ffprobeの実行や入出力に失敗しました。</exception>
    /// <exception cref="OperationCanceledException">ffprobeの実行が中断されました。</exception>
    internal static async Task<VideoInfo> ReadAsync(string ffprobe, string source, CancellationToken token)
    {
        var json = await ProcessRunner.RunAsync(ffprobe, Path.GetDirectoryName(source)!,
        [
            "-v", "error", "-select_streams", "V", "-of", "json", "-show_entries",
            "format=start_time,duration:stream=index,width,height,sample_aspect_ratio,start_time,duration:stream_disposition=default:stream_side_data=rotation",
            @".\" + Path.GetFileName(source),
        ], token);

        ProbeResult? result;
        try
        {
            result = JsonSerializer.Deserialize(json, ProbeJsonContext.Default.ProbeResult);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("ffprobeの動画情報を読み取れません。", error);
        }

        if (result?.Streams is not { Length: > 0, } streams)
        {
            throw new InvalidDataException("動画ストリームが見つかりません。");
        }

        var stream = Array.Find(streams, candidate => candidate.Disposition?.Default == 1) ?? streams[0];
        if (stream.Index is not >= 0 || stream.Width is not > 0 || stream.Height is not > 0)
        {
            throw new InvalidDataException("動画ストリームの番号または寸法を取得できません。");
        }

        var start = TryReadNumber(stream.StartTime, out var streamStart) &&
                    TryReadNumber(result.Format?.StartTime, out var formatStart)
            ? Math.Max(0, streamStart - formatStart)
            : 0;
        if (!TryReadNumber(stream.Duration, out var duration) || duration <= 0)
        {
            TryReadNumber(result.Format?.Duration, out var containerDuration);
            duration = containerDuration - start;
        }

        if (!(duration > 0) || !double.IsFinite(start + duration) || start + duration >= long.MaxValue / 1_000_000d)
        {
            throw new InvalidDataException("動画の有効な長さを取得できません。");
        }

        var aspectRatio = (double)stream.Width.Value / stream.Height.Value *
                          ReadSampleAspectRatio(stream.SampleAspectRatio);
        if (stream.SideDataList?.FirstOrDefault(data => data.Rotation.HasValue)?.Rotation is double rotation &&
            Math.Abs(Math.Abs(Math.IEEERemainder(rotation, 180)) - 90) < 0.01)
        {
            aspectRatio = 1 / aspectRatio;
        }

        return new VideoInfo(stream.Index.Value, start, duration, aspectRatio);
    }

    private static bool TryReadNumber(string? value, out double number) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private static double ReadSampleAspectRatio(string? value)
    {
        if (value is null or "" or "N/A" or "0:1")
        {
            return 1;
        }

        var colon = value.IndexOf(':');
        if (colon > 0 &&
            int.TryParse(value.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out var numerator) &&
            int.TryParse(value.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture,
                out var denominator) &&
            numerator > 0 && denominator > 0)
        {
            return (double)numerator / denominator;
        }

        throw new InvalidDataException($"動画の画素の縦横比を読み取れません。 {value}");
    }
}

/// <summary>ffprobeが返した動画ストリームとコンテナーの情報です。</summary>
/// <param name="Streams">カバー画像を除いた動画ストリームです。動画がなければ空または <see langword="null" /> です。</param>
/// <param name="Format">コンテナーの時刻情報です。</param>
internal sealed record ProbeResult(ProbeStream[]? Streams, ProbeFormat? Format);

/// <summary>ffprobeが返した動画ストリームの情報です。</summary>
/// <param name="Index">入力内のストリーム番号です。</param>
/// <param name="Width">符号化された映像の幅です。</param>
/// <param name="Height">符号化された映像の高さです。</param>
/// <param name="SampleAspectRatio">画素の縦横比をコロン区切りで表した文字列です。</param>
/// <param name="StartTime">ストリームの開始時刻を秒で表した文字列です。</param>
/// <param name="Duration">ストリームの長さを秒で表した文字列です。</param>
/// <param name="Disposition">既定のストリームかどうかを示す情報です。</param>
/// <param name="SideDataList">映像の回転など、ストリームに付随する情報です。</param>
internal sealed record ProbeStream(
    int? Index,
    int? Width,
    int? Height,
    string? SampleAspectRatio,
    string? StartTime,
    string? Duration,
    ProbeDisposition? Disposition,
    ProbeSideData[]? SideDataList);

/// <summary>ffprobeが返したストリームの既定フラグです。</summary>
/// <param name="Default">既定ストリームであれば1です。</param>
internal sealed record ProbeDisposition(int Default);

/// <summary>ffprobeが返した映像ストリームの付随情報です。</summary>
/// <param name="Rotation">表示回転の角度です。付随情報に角度が含まれなければ <see langword="null" /> です。</param>
internal sealed record ProbeSideData(double? Rotation);

/// <summary>ffprobeが返したコンテナーの時刻情報です。</summary>
/// <param name="StartTime">コンテナーの開始時刻を秒で表した文字列です。</param>
/// <param name="Duration">コンテナーの長さを秒で表した文字列です。</param>
internal sealed record ProbeFormat(string? StartTime, string? Duration);

/// <summary>Native AOTでffprobeのJSONを読み取るための型情報を提供します。</summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(ProbeResult))]
internal partial class ProbeJsonContext : JsonSerializerContext;
