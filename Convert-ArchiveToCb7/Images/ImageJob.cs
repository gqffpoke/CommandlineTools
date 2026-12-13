namespace Convert_ArchiveToCb7.Images;

/// <summary>入力の画像形式に応じた変換と採用の方針を表します。</summary>
internal enum ImageMode
{
    /// <summary>既存のJPEG XLと <c>--distance=0</c> での再エンコード結果を比較します。</summary>
    ReencodeJxl,

    /// <summary>元のJPEGと <c>--lossless_jpeg=1</c> での可逆変換結果を比較します。</summary>
    LosslessJpeg,

    /// <summary>元画像と <c>--distance=0</c> および <c>--distance=1</c> の出力から最小サイズの候補を採用します。</summary>
    Smallest,
}

/// <summary>入力の画像1枚に対する変換計画を表します。</summary>
/// <param name="Source">入力ルートを基準とする元画像の相対パスです。</param>
/// <param name="Destination">JPEG XLを採用した場合の、収録先の相対パスです。</param>
/// <param name="Mode">画像の変換と候補の選び方です。</param>
internal sealed record ImageJob(string Source, string Destination, ImageMode Mode);
