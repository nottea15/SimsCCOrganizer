using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;

namespace SimsModManager.Core.Operations;

/// <summary>
/// Runs every file change in the app as a write-ahead journaled batch (the same idea as a database's WAL):
/// pre-flight checks → persist the whole batch → execute the steps one by one, recording each right after it
/// succeeds. Whatever happens (a failed step, a crash, a power cut) the journal knows exactly what is done, so
/// the batch can be resumed or rolled back, and a finished one can be undone.
/// </summary>
/// <remarks>
/// Journal writes never use the caller's cancellation token: once a change is on disk it must be recorded, even
/// if the app is closing. Cancellation is honoured between steps; the batch then stops as Failed, ready to retry
/// or roll back. One batch runs at a time, across processes too: a lock file next to the trash is held for the whole
/// batch, so a second copy of the app can't resume or roll back a batch that is still running in the first.
/// </remarks>
public sealed partial class OperationJournal(
    OperationRepository operations,
    GameProcessWatcher game,
    JournalOptions options,
    TimeProvider time,
    ILogger<OperationJournal>? logger = null) : IDisposable
{
    private readonly ILogger _logger = logger ?? NullLogger<OperationJournal>.Instance;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private FileStream? _processLock;

    /// <summary>For tests: decides whether two paths are on the same volume (to force the cross-volume copy path).</summary>
    internal Func<string, string, bool> SameVolume { get; init; } = StepExecutor.IsSameVolume;

    /// <summary>
    /// For tests: called after a step's change is on disk and before it is recorded. Throwing from it simulates
    /// the app dying at the worst possible moment.
    /// </summary>
    internal Action<JournalStep>? AfterStepExecuted { get; init; }

    public string TrashRoot => options.TrashRoot;

    /// <summary>The app's merge archives (see <see cref="JournalOptions.MergeRoot"/>).</summary>
    public string MergeRoot => options.MergeRoot;

    /// <summary>Checks, persists and runs a new batch.</summary>
    /// <exception cref="OperationRefusedException">A pre-flight check failed; nothing was persisted or changed.</exception>
    public async Task<OperationResult> RunAsync(
        LibraryInfo library, OperationPlan plan, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (plan.Steps.Count == 0)
        {
            throw new OperationRefusedException("There is nothing to do.");
        }

        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            var paths = PathsFor(library);
            await EnsureCanStartCoreAsync(library, ct).ConfigureAwait(false);

            var reasons = Preflight.Check(plan.Steps, paths, options.TrashRoot, SameVolume);
            if (reasons.Count > 0)
            {
                throw new OperationRefusedException(reasons);
            }

            var id = await operations.PersistAsync(library.Id, plan, options.TrashRoot, Now, CancellationToken.None).ConfigureAwait(false);
            LogStarted(_logger, id, plan.Kind, plan.Steps.Count);
            return await ExecuteAsync(library, id, paths, progress, ct).ConfigureAwait(false);
        }
        finally
        {
            Release();
        }
    }

    /// <summary>
    /// Refuses now what <see cref="RunAsync"/> would refuse anyway (the game is running, a batch waits for a decision),
    /// for work that spends a while preparing its batch first (a merge zips and writes hundreds of MB): the user hears
    /// at once, and nothing is prepared in vain. <see cref="RunAsync"/> still checks again right before acting.
    /// </summary>
    /// <exception cref="OperationRefusedException">A batch couldn't start now.</exception>
    public Task EnsureCanStartAsync(LibraryInfo library, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        return EnsureCanStartCoreAsync(library, ct);
    }

    private async Task EnsureCanStartCoreAsync(LibraryInfo library, CancellationToken ct)
    {
        await EnsureGameClosedAsync(ct).ConfigureAwait(false);

        // A batch waiting for a decision may still have files "in flight"; a new batch touching them could make
        // its resume or roll back misread the disk. Settle it first. (An undo is a new batch, so it waits too.)
        if (await operations.ListNeedingAttentionAsync(library.Id, CancellationToken.None).ConfigureAwait(false) is [var pending, ..])
        {
            throw new OperationRefusedException($"\"{pending.Description}\" didn't finish. Resume it, roll it back or keep it as it is first.");
        }
    }

    /// <summary>Continues an interrupted or failed batch from its first step that isn't done ("Resume" / "Retry").</summary>
    public async Task<OperationResult> ResumeAsync(
        LibraryInfo library, long operationId, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            var record = await GetForAsync(library, operationId).ConfigureAwait(false);
            if (record.Status is not (OperationStatus.Running or OperationStatus.Failed))
            {
                throw new OperationRefusedException($"\"{record.Description}\" can't be resumed: it is {record.Status}.");
            }

            await EnsureGameClosedAsync(ct).ConfigureAwait(false);
            await operations.SetStatusAsync(operationId, OperationStatus.Running, Now, CancellationToken.None).ConfigureAwait(false);
            return await ExecuteAsync(library, operationId, PathsFor(library), progress, ct).ConfigureAwait(false);
        }
        finally
        {
            Release();
        }
    }

    /// <summary>Reverses a batch's done steps in reverse order, leaving the files where they were before it started.</summary>
    public async Task<OperationResult> RollBackAsync(
        LibraryInfo library, long operationId, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            var record = await GetForAsync(library, operationId).ConfigureAwait(false);
            if (record.Status is not (OperationStatus.Running or OperationStatus.Failed or OperationStatus.RollingBack))
            {
                throw new OperationRefusedException($"\"{record.Description}\" can't be rolled back: it is {record.Status}. Use Undo instead.");
            }

            await EnsureGameClosedAsync(ct).ConfigureAwait(false);
            return await RollBackStepsAsync(library, operationId, PathsFor(library), progress).ConfigureAwait(false);
        }
        finally
        {
            Release();
        }
    }

    /// <summary>
    /// Keeps a stopped batch's partial result as it is. Nothing on disk changes. Not for a batch that is rolling back:
    /// that one can only be continued, or its files would be left half in, half out.
    /// </summary>
    public async Task AbandonAsync(long operationId, CancellationToken ct = default)
    {
        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            var record = await GetAsync(operationId).ConfigureAwait(false);
            if (!record.CanAbandon)
            {
                throw new OperationRefusedException($"\"{record.Description}\" is {record.Status}; there's nothing to dismiss.");
            }

            await operations.SetStatusAsync(operationId, OperationStatus.Abandoned, Now, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Release();
        }
    }

    /// <summary>Reverses a finished batch with a new batch of its inverse steps (so the undo shows in History, too).</summary>
    /// <exception cref="OperationRefusedException">The batch can't be undone, or the pre-flight checks failed (for
    /// example, a file was moved again since).</exception>
    public async Task<OperationResult> UndoAsync(
        LibraryInfo library, long operationId, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        var record = await GetForAsync(library, operationId).ConfigureAwait(false);
        if (!record.CanUndo)
        {
            throw new OperationRefusedException($"\"{record.Description}\" can't be undone.");
        }

        var steps = await operations.GetStepsAsync(operationId, CancellationToken.None).ConfigureAwait(false);
        var plan = OperationPlanner.Undo(new GamePaths(library.RootPath), record, steps);
        return await RunAsync(library, plan, progress, ct).ConfigureAwait(false);
    }

    private async Task<OperationResult> ExecuteAsync(
        LibraryInfo library, long operationId, JournalPaths paths, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var steps = await operations.GetStepsAsync(operationId, CancellationToken.None).ConfigureAwait(false);
        var executor = new StepExecutor(SameVolume);
        var done = steps.Count(s => s.Status is StepStatus.Done or StepStatus.Skipped);

        foreach (var step in steps.Where(s => s.Status is StepStatus.Planned or StepStatus.Failed))
        {
            if (ct.IsCancellationRequested)
            {
                return await StopAsync(operationId, step, "Cancelled before this step.").ConfigureAwait(false);
            }

            progress?.Report(new OperationProgress(done, steps.Count, step.Source));
            StepStatus status;
            try
            {
                status = await executor.ExecuteAsync(step.Action, paths.Resolve(step.Source), paths.ResolveOptional(step.Target), ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                LogStepFailed(_logger, operationId, step.Seq, e);
                return await StopAsync(operationId, step, e.Message).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Only the hash check of a cross-volume copy observes the token. It can leave a .ccpartial copy behind,
                // which a retry replaces and a roll back removes; the source is untouched.
                return await StopAsync(operationId, step, "Cancelled during this step.").ConfigureAwait(false);
            }

            AfterStepExecuted?.Invoke(step);
            var change = status == StepStatus.Done ? new PlannedStep(step.Action, step.Source, step.Target) : null;
            await operations.MarkStepAsync(library.Id, step.Id, status, null, change, Now, CancellationToken.None).ConfigureAwait(false);
            done++;
        }

        progress?.Report(new OperationProgress(steps.Count, steps.Count, null));
        await operations.SetStatusAsync(operationId, OperationStatus.Done, Now, CancellationToken.None).ConfigureAwait(false);
        LogFinished(_logger, operationId, OperationStatus.Done);
        return new OperationResult(operationId, OperationStatus.Done, null);
    }

    private async Task<OperationResult> StopAsync(long operationId, JournalStep step, string error)
    {
        await operations.MarkStepAsync(0, step.Id, StepStatus.Failed, error, null, Now, CancellationToken.None).ConfigureAwait(false);
        await operations.SetStatusAsync(operationId, OperationStatus.Failed, Now, CancellationToken.None).ConfigureAwait(false);
        return new OperationResult(operationId, OperationStatus.Failed, error);
    }

    private async Task<OperationResult> RollBackStepsAsync(
        LibraryInfo library, long operationId, JournalPaths paths, IProgress<OperationProgress>? progress)
    {
        await operations.SetStatusAsync(operationId, OperationStatus.RollingBack, Now, CancellationToken.None).ConfigureAwait(false);
        await RecordUnrecordedMovesAsync(library, paths, await operations.GetStepsAsync(operationId, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
        var steps = await operations.GetStepsAsync(operationId, CancellationToken.None).ConfigureAwait(false);
        var toReverse = steps.Where(s => s.Status == StepStatus.Done).OrderByDescending(s => s.Seq).ToList();
        var executor = new StepExecutor(SameVolume);

        for (var i = 0; i < toReverse.Count; i++)
        {
            var step = toReverse[i];
            var inverse = step.Inverse();
            progress?.Report(new OperationProgress(i, toReverse.Count, inverse.Source));


            StepStatus status;
            try
            {
                status = await executor.ExecuteAsync(inverse.Action, paths.Resolve(inverse.Source), paths.ResolveOptional(inverse.Target), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                // Stays RollingBack: the user can continue once the cause is fixed (e.g. a file is unlocked).
                LogStepFailed(_logger, operationId, step.Seq, e);
                await operations.SetStepErrorAsync(step.Id, $"Couldn't undo: {e.Message}", CancellationToken.None).ConfigureAwait(false);
                return new OperationResult(operationId, OperationStatus.RollingBack, e.Message);
            }

            AfterStepExecuted?.Invoke(step);
            await operations.MarkStepAsync(library.Id, step.Id, StepStatus.RolledBack, null,
                status == StepStatus.Done ? inverse : null, Now, CancellationToken.None).ConfigureAwait(false);
        }

        // Steps that never completed may have left a copy behind (an interrupted cross-volume move): tidy those up.
        foreach (var step in steps.Where(s => s.Status is StepStatus.Planned or StepStatus.Failed && s.Action is StepAction.Move or StepAction.Trash && s.Target is not null))
        {
            try
            {
                await executor.DiscardIncompleteMoveAsync(paths.Resolve(step.Source), paths.Resolve(step.Target!), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                LogStepFailed(_logger, operationId, step.Seq, e); // a leftover copy is clutter, not lost data
            }
        }

        progress?.Report(new OperationProgress(toReverse.Count, toReverse.Count, null));
        await operations.SetStatusAsync(operationId, OperationStatus.RolledBack, Now, CancellationToken.None).ConfigureAwait(false);
        LogFinished(_logger, operationId, OperationStatus.RolledBack);
        return new OperationResult(operationId, OperationStatus.RolledBack, null);
    }

    /// <summary>
    /// A crash between "file moved" and "step recorded" leaves a step that looks undone but whose file is at the
    /// target. Before rolling back, such moves are recorded as done, so the roll back brings those files home too.
    /// Only file steps are reconciled: an unrecorded folder creation costs at most an empty folder.
    /// </summary>
    private async Task RecordUnrecordedMovesAsync(LibraryInfo library, JournalPaths paths, IReadOnlyList<JournalStep> steps)
    {
        foreach (var step in steps.Where(s => s.Status is StepStatus.Planned or StepStatus.Failed && s.Action is StepAction.Move or StepAction.Trash))
        {
            bool moved;
            try
            {
                moved = step.Target is not null && !File.Exists(paths.Resolve(step.Source)) && File.Exists(paths.Resolve(step.Target));
            }
            catch (InvalidOperationException e)
            {
                // A stored path that no longer resolves (the trash folder moved?): leave the step, report it, carry on.
                LogStepFailed(_logger, step.Id, step.Seq, e);
                await operations.SetStepErrorAsync(step.Id, e.Message, CancellationToken.None).ConfigureAwait(false);
                continue;
            }

            if (moved)
            {
                await operations.MarkStepAsync(library.Id, step.Id, StepStatus.Done, null,
                    new PlannedStep(step.Action, step.Source, step.Target), Now, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task EnterAsync(CancellationToken ct)
    {
        if (!await _gate.WaitAsync(TimeSpan.Zero, ct).ConfigureAwait(false))
        {
            throw new OperationRefusedException("Another operation is still running. Wait for it to finish.");
        }

        try
        {
            Directory.CreateDirectory(options.TrashRoot);

            // FileShare.None: while this handle is open, no other process can open the file. Closed in Release.
            _processLock = new FileStream(options.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e)
        {
            _gate.Release();
            throw new OperationRefusedException("Another copy of CC Organizer is changing files right now. Wait for it to finish.", e);
        }
        catch
        {
            _gate.Release();
            throw;
        }
    }

    private void Release()
    {
        _processLock?.Dispose();
        _processLock = null;
        _gate.Release();
    }

    /// <summary>Checks right before acting (CLAUDE.md rule 4). A failed check counts as "running": never guess "safe".</summary>
    private async Task EnsureGameClosedAsync(CancellationToken ct)
    {
        bool running;
        try
        {
            running = await game.IsGameRunningAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new OperationRefusedException("Couldn't check whether The Sims 4 is running, so nothing was changed. Try again.", e);
        }

        if (running)
        {
            throw new OperationRefusedException("The Sims 4 is running. Close the game first: changing mods while it runs can break your save.");
        }
    }

    /// <summary>The batch, which must belong to <paramref name="library"/>: its relative paths mean nothing in another root.</summary>
    private async Task<OperationRecord> GetForAsync(LibraryInfo library, long operationId)
    {
        var record = await GetAsync(operationId).ConfigureAwait(false);
        return record.LibraryId == library.Id
            ? record
            : throw new OperationRefusedException($"\"{record.Description}\" belongs to another Sims 4 folder.");
    }

    private async Task<OperationRecord> GetAsync(long operationId) =>
        await operations.GetAsync(operationId, CancellationToken.None).ConfigureAwait(false)
        ?? throw new OperationRefusedException($"Operation {operationId} doesn't exist.");

    private JournalPaths PathsFor(LibraryInfo library) => new(new GamePaths(library.RootPath), options.TrashRoot, options.MergeRoot);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public void Dispose()
    {
        _processLock?.Dispose();
        _gate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Operation {Id} ({Kind}) started with {Steps} steps")]
    private static partial void LogStarted(ILogger logger, long id, OperationKind kind, int steps);

    [LoggerMessage(Level = LogLevel.Information, Message = "Operation {Id} finished: {Status}")]
    private static partial void LogFinished(ILogger logger, long id, OperationStatus status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operation {Id} step {Seq} failed")]
    private static partial void LogStepFailed(ILogger logger, long id, int seq, Exception exception);
}
