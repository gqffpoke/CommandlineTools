using System.Diagnostics;
using Sample = Video.Program.EncodeSample;
using Snapshot = Video.Program.Snapshot;

namespace Video.Tests;

/// <summary>実際の電源状態やシステム日時を変更せず、経過時間と表示値を検証します。</summary>
public sealed class ActiveTimerTests
{
    /// <summary>通常の待機は実時計と同程度に計上し、FFmpeg の報告値を維持します。</summary>
    [Test]
    public async Task NormalWait()
    {
        var watch = Stopwatch.StartNew();
        var timer = new ActiveTimer();
        var before = watch.Elapsed;
        await Task.Delay(150);
        var elapsed = timer.Elapsed;
        await Assert.That(elapsed > TimeSpan.Zero && elapsed <= watch.Elapsed).IsTrue();
        await Assert.That(elapsed >= watch.Elapsed - before - TimeSpan.FromMilliseconds(50)).IsTrue();
        await Assert.That(timer.RateCorrection()).IsNull();
        var sample = Sample.Parse(new()
        {
            ["speed"] = "1.23x",
            ["fps"] = "29.97",
            ["frame"] = "12",
            ["out_time_us"] = "100000"
        }, timer.RateCorrection());
        var state = new Snapshot(0, 1, 10, elapsed, sample);
        await Assert.That(state.Speed).IsEqualTo("1.23x");
        await Assert.That(state.Fps).IsEqualTo("29.97");
    }

    /// <summary>8 時間のスリープ直後は経過時間が増えず、前後各 1 時間だけが計上されます。</summary>
    [Test]
    public async Task Overnight()
    {
        var awake = TimeSpan.FromHours(50);
        var total = TimeSpan.FromHours(70);
        var timer = new ActiveTimer(() => awake, () => total);
        awake += TimeSpan.FromHours(1);
        total += TimeSpan.FromHours(1);
        await Assert.That(timer.RateCorrection()).IsNull();
        total += TimeSpan.FromHours(8);
        await Assert.That(timer.Elapsed).IsEqualTo(TimeSpan.FromHours(1));
        await Assert.That(timer.RateCorrection()).IsEqualTo(TimeSpan.FromHours(1));
        awake += TimeSpan.FromHours(1);
        total += TimeSpan.FromHours(1);
        var sample = Sample.Parse(new()
        {
            ["speed"] = "0.1x",
            ["fps"] = "3.00",
            ["frame"] = "108000",
            ["out_time_us"] = "3600000000"
        }, timer.RateCorrection());
        var state = new Snapshot(0, 1, 5400, timer.Elapsed, sample);
        await Assert.That(state.Summary()).Contains("Elapsed 02:00:00 ETA 01:00:00");
        await Assert.That(state.Speed).IsEqualTo("0.50x");
        await Assert.That(state.Fps).IsEqualTo("15.00");
    }

    /// <summary>複数回の休止を挟んでも日をまたぐ所要時間を保持します。</summary>
    [Test]
    public async Task MultipleSleeps()
    {
        var awake = TimeSpan.Zero;
        var total = TimeSpan.Zero;
        var timer = new ActiveTimer(() => awake, () => total);
        for (var i = 1; i <= 3; i++)
        {
            awake += TimeSpan.FromHours(9);
            total += TimeSpan.FromHours(9);
            total += TimeSpan.FromHours(i);
            await Assert.That(timer.Elapsed).IsEqualTo(TimeSpan.FromHours(9 * i));
        }
        var state = new Snapshot(0, 1, 100, timer.Elapsed, new Sample());
        await Assert.That(state.Summary()).Contains("Elapsed 27:00:00");
        await Assert.That(timer.RateCorrection()).IsEqualTo(TimeSpan.FromHours(27));
    }

    /// <summary>稼働時間を変えずに比較時計だけを前後させても所要時間は変わりません。</summary>
    [Test]
    public async Task IndependentOfOtherClocks()
    {
        var awake = TimeSpan.FromSeconds(10);
        var other = TimeSpan.FromDays(30);
        var timer = new ActiveTimer(() => awake, () => other);
        awake += TimeSpan.FromSeconds(2);
        foreach (var change in new[] { 1, -2, 1 })
        {
            other += TimeSpan.FromDays(change);
            await Assert.That(timer.Elapsed).IsEqualTo(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>計測開始直後や欠損時に無限大や誤った残り時間を返しません。</summary>
    [Test]
    public async Task StartupAndMissingValues()
    {
        foreach (var elapsed in new[] { TimeSpan.Zero, TimeSpan.FromTicks(1), TimeSpan.FromSeconds(1) })
        {
            var sample = Sample.Parse(new() { ["frame"] = "1", ["out_time_us"] = "0" }, elapsed);
            var state = new Snapshot(0, 1, 60, elapsed, sample);
            await Assert.That(state.Fps).IsEqualTo("0.00");
            await Assert.That(state.Speed).IsEqualTo(elapsed == TimeSpan.Zero ? "N/A" : "0.00x");
            await Assert.That(state.Eta).IsEqualTo("N/A");
        }
        var missing = Sample.Parse(new() { ["out_time_us"] = "N/A", ["speed"] = "0.01x" }, TimeSpan.FromHours(2));
        await Assert.That(missing.Speed).IsNull();
        await Assert.That(missing.Fps).IsNull();
    }
}
