using SimsModManager.Core.Game;

namespace SimsModManager.Core.Tests.Game;

public sealed class GameProcessWatcherTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(5);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IsGameRunning_UsesTheCheck(bool running) =>
        Assert.Equal(running, await new GameProcessWatcher(() => running).IsGameRunningAsync());

    [Fact]
    public async Task Watch_YieldsCurrentState_ThenOnlyChanges()
    {
        // The check reports: off, off, on, on, on, off, … → the watcher should yield off, on, off.
        bool[] sequence = [false, false, true, true, true, false];
        var calls = 0;
        var watcher = new GameProcessWatcher(() => sequence[Math.Min(Interlocked.Increment(ref calls) - 1, sequence.Length - 1)]);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var seen = new List<bool?>();
        await foreach (var running in watcher.WatchAsync(Fast, cts.Token))
        {
            seen.Add(running);
            if (seen.Count == 3)
            {
                break;
            }
        }

        Assert.Equal([false, true, false], seen);
    }

    [Fact]
    public async Task Watch_AFailedCheck_YieldsUnknown_AndKeepsPolling()
    {
        var calls = 0;
        var watcher = new GameProcessWatcher(() => Interlocked.Increment(ref calls) switch
        {
            1 => throw new InvalidOperationException("process list unavailable"),
            _ => true,
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var seen = new List<bool?>();
        await foreach (var running in watcher.WatchAsync(Fast, cts.Token))
        {
            seen.Add(running);
            if (seen.Count == 2)
            {
                break;
            }
        }

        Assert.Equal([null, true], seen);
    }

    [Fact]
    public async Task Watch_EndsWhenCancelled()
    {
        var watcher = new GameProcessWatcher(() => false);
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in watcher.WatchAsync(Fast, cts.Token))
            {
                cts.Cancel();
            }
        });
    }

    [Fact]
    public void ProcessNames_HaveNoExtension() =>
        Assert.All(GameProcessWatcher.ProcessNames, name => Assert.False(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)));
}
