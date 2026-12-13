using New_Thumbnail.Infrastructure;
using Thumbnail = New_Thumbnail.Program;

namespace New_Thumbnail.Tests;

public sealed class ParallelProcessingTests
{
    [Test]
    public async Task JobsUseCommandLineThenConfigThenClampedDefault()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = root.CreateSubdirectory(".config/new-thumbnail");
            File.WriteAllText(Path.Combine(folder.FullName, "config"), "-j 1\n--jobs=3 # last wins");
            var config = SheetConfig.Read(root.FullName);
            await Assert.That(Thumbnail.ResolveJobs(8, config.Jobs, 4)).IsEqualTo(8);
            await Assert.That(Thumbnail.ResolveJobs(null, config.Jobs, 4)).IsEqualTo(3);
            foreach (var (cpu, jobs) in new[] { (1, 1), (7, 1), (8, 2), (15, 3), (16, 4), (64, 4), })
            {
                await Assert.That(Thumbnail.ResolveJobs(null, null, cpu)).IsEqualTo(jobs);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    [Arguments(16, 1)]
    [Arguments(16, 4)]
    [Arguments(2, 8)]
    public async Task WorkersRespectLimit(int count, int limit)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = 0;
        var completed = 0;
        var exceeded = 0;
        await Thumbnail.RunBatchAsync(count, limit, async (_, token) =>
        {
            var current = Interlocked.Increment(ref running);
            if (current > limit)
            {
                Interlocked.Exchange(ref exceeded, 1);
            }

            if (current == Math.Min(count, limit))
            {
                release.TrySetResult();
            }

            await release.Task.WaitAsync(token);
            Interlocked.Decrement(ref running);
            Interlocked.Increment(ref completed);
        }, timeout.Token);
        await Assert.That(exceeded).IsEqualTo(0);
        await Assert.That(completed).IsEqualTo(count);
    }

    [Test]
    public async Task FreeWorkerStartsNextVideoWhileFirstIsBusy()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Thumbnail.RunBatchAsync(3, 2, async (index, token) =>
        {
            if (index == 0)
            {
                await third.Task.WaitAsync(token);
            }
            else if (index == 2)
            {
                third.SetResult();
            }
        }, timeout.Token);
    }

    [Test]
    public async Task CancellationStopsScheduling()
    {
        using var cancel = new CancellationTokenSource();
        var started = 0;
        try
        {
            await Thumbnail.RunBatchAsync(20, 2, async (_, token) =>
            {
                if (Interlocked.Increment(ref started) == 2)
                {
                    cancel.Cancel();
                }

                await Task.Delay(Timeout.Infinite, token);
            }, cancel.Token).WaitAsync(TimeSpan.FromSeconds(20));
            throw new InvalidOperationException("キャンセルされませんでした。");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            await Assert.That(started).IsEqualTo(2);
        }
    }

    [Test]
    public async Task OrderedOutputSkipsFailuresAndFlushesCommittedFilesOnCancel()
    {
        using var writer = new StringWriter();
        var jobs = Enumerable.Range(0, 7).Select(i => new VideoJob($"{i}", $"{i}.jxl", false)).ToArray();
        var progress = new BatchProgress(jobs, writer);
        for (var i = 0; i < 6; i++)
        {
            progress.Start(i);
        }

        progress.Complete(5, JobStatus.Succeeded);
        progress.Complete(3, JobStatus.Succeeded);
        progress.Complete(2, JobStatus.Skipped);
        progress.Complete(1, JobStatus.Failed);
        await Assert.That(writer.ToString()).IsEqualTo("");
        progress.Complete(0, JobStatus.Succeeded);
        await Assert.That(writer.ToString()).IsEqualTo($"0.jxl{writer.NewLine}3.jxl{writer.NewLine}");
        progress.Finish(true);
        await Assert.That(writer.ToString()).IsEqualTo($"0.jxl{writer.NewLine}3.jxl{writer.NewLine}5.jxl{writer.NewLine}");
        await Assert.That(progress.Failed).IsEqualTo(1);
    }
}
