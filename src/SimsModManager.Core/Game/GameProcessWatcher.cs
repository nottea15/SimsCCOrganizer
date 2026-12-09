using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SimsModManager.Core.Game;

/// <summary>
/// Tells whether The Sims 4 is running. File operations must refuse to start while it is (CLAUDE.md rule 4):
/// the game keeps packages open and caches them, so changing Mods under it corrupts its view of the folder.
/// </summary>
public sealed class GameProcessWatcher
{
    private readonly Func<bool> _isGameRunning;

    /// <summary>Watches the real game processes.</summary>
    public GameProcessWatcher()
        : this(IsAnyGameProcessRunning)
    {
    }

    /// <summary>For tests: <paramref name="isGameRunning"/> replaces the process lookup.</summary>
    public GameProcessWatcher(Func<bool> isGameRunning)
    {
        _isGameRunning = isGameRunning;
    }

    /// <summary>
    /// Process names without ".exe": the default DirectX 11 build and the legacy DirectX 9 build that the
    /// launcher offers for older GPUs.
    /// </summary>
    public static IReadOnlyList<string> ProcessNames { get; } = ["TS4_x64", "TS4_DX9_x64"];

    /// <summary>Checks once. Listing processes takes a few milliseconds, so it runs on the thread pool.</summary>
    public Task<bool> IsGameRunningAsync(CancellationToken ct = default) => Task.Run(_isGameRunning, ct);

    /// <summary>
    /// For display: yields the current state right away, then again each time it changes, checking every
    /// <paramref name="interval"/>. <c>null</c> means the check itself failed; polling carries on, so a passing
    /// glitch recovers. Runs until <paramref name="ct"/> is cancelled, which ends it with an
    /// <see cref="OperationCanceledException"/>. File operations must not rely on this stream: they call
    /// <see cref="IsGameRunningAsync"/> right before they start, and treat a failure as "running".
    /// </summary>
    public async IAsyncEnumerable<bool?> WatchAsync(TimeSpan interval, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var last = await TryCheckAsync(ct).ConfigureAwait(false);
        yield return last;

        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            var now = await TryCheckAsync(ct).ConfigureAwait(false);
            if (now != last)
            {
                last = now;
                yield return now;
            }
        }
    }

    private async Task<bool?> TryCheckAsync(CancellationToken ct)
    {
        try
        {
            return await IsGameRunningAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Listing processes can fail (e.g. Win32Exception, InvalidOperationException). Unknown, not "not running".
            return null;
        }
    }

    private static bool IsAnyGameProcessRunning()
    {
        foreach (var name in ProcessNames)
        {
            var processes = Process.GetProcessesByName(name);

            // Each Process holds an OS handle; we only needed to know they exist.
            foreach (var process in processes)
            {
                process.Dispose();
            }

            if (processes.Length > 0)
            {
                return true;
            }
        }

        return false;
    }
}
