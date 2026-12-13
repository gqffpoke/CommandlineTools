using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Video;

/// <summary>PC の稼働時間で経過を測定します。CPU の割り当て待ちや I/O 待ちも含みます。</summary>
internal sealed partial class ActiveTimer
{
    private readonly Func<TimeSpan> readActive;
    private readonly Func<TimeSpan> readTotal;
    private readonly TimeSpan activeStart;
    private readonly TimeSpan totalStart;

    // Kernel32.dll が直接エクスポートしない環境でも使える API セットを指定する。
    [LibraryImport("api-ms-win-core-realtime-l1-1-1.dll")]
    private static partial void QueryUnbiasedInterruptTimePrecise(out ulong ticks);

    private static TimeSpan ReadActive()
    {
        // Windows の 100 ns 単位は TimeSpan の 1 tick と同じ。
        QueryUnbiasedInterruptTimePrecise(out var ticks);
        return TimeSpan.FromTicks(checked((long)ticks));
    }

    /// <summary>現在の稼働時間を起点に計測を開始します。</summary>
    internal ActiveTimer() : this(ReadActive, () => Stopwatch.GetElapsedTime(0)) { }

    /// <summary>同じ単位で進む二つの単調時計を使って計測を開始します。</summary>
    /// <param name="readActive">スリープ・休止時間を除く時計です。</param>
    /// <param name="readTotal">復帰判定のためだけに使うスリープ込みの時計です。</param>
    internal ActiveTimer(Func<TimeSpan> readActive, Func<TimeSpan> readTotal)
    {
        this.readActive = readActive;
        this.readTotal = readTotal;
        activeStart = readActive();
        totalStart = readTotal();
    }

    /// <summary>計測開始からのスリープ・休止時間を除く経過時間を返します。</summary>
    internal TimeSpan Elapsed => readActive() - activeStart;

    /// <summary>FFmpeg の報告値にスリープの補正が必要か判定します。</summary>
    /// <returns>補正が必要な場合は稼働中の経過時間、通常時は null です。</returns>
    internal TimeSpan? RateCorrection()
    {
        // 稼働時間の測定区間の内側で比較用の時計を読む。呼び出し間の
        // スレッドの中断をスリープと誤認せず、時計の微小な差も無視する。
        var total = readTotal() - totalStart;
        var active = Elapsed;
        return total - active > TimeSpan.FromMilliseconds(10) ? active : null;
    }
}
