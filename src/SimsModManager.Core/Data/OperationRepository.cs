using System.Globalization;
using Dapper;
using SimsModManager.Core.Operations;

namespace SimsModManager.Core.Data;

/// <summary>
/// The <c>operations</c> and <c>operation_steps</c> tables: the write-ahead journal behind every file change.
/// Only <see cref="OperationJournal"/> writes here; History reads.
/// </summary>
public sealed class OperationRepository(Database database)
{
    private const string OperationColumns = """
        o.id AS Id, o.library_id AS LibraryId, o.kind AS Kind, o.description AS Description, o.status AS Status,
        o.undo_of AS UndoOf, o.created_utc AS CreatedUtc, o.finished_utc AS FinishedUtc,
        (SELECT COUNT(*) FROM operation_steps s WHERE s.operation_id = o.id AND s.action IN ('Move', 'Trash')) AS Files,
        (SELECT MAX(u.id) FROM operations u WHERE u.undo_of = o.id AND u.status IN ('Done', 'Running', 'Failed', 'RollingBack')) AS UndoneBy
        """;

    /// <summary>
    /// Writes the batch and all its steps in one transaction, already <see cref="OperationStatus.Running"/>.
    /// Trash steps get their target here: <paramref name="trashRoot"/>\&lt;id&gt;-&lt;time&gt;\&lt;source path&gt;.
    /// </summary>
    internal Task<long> PersistAsync(long libraryId, OperationPlan plan, string trashRoot, DateTime nowUtc, CancellationToken ct) =>
        database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                """
                INSERT INTO operations (library_id, kind, description, status, undo_of, created_utc, started_utc)
                VALUES (@libraryId, @kind, @description, @status, @undoOf, @now, @now)
                RETURNING id
                """,
                new
                {
                    libraryId,
                    kind = plan.Kind.ToString(),
                    description = plan.Description,
                    status = nameof(OperationStatus.Running),
                    undoOf = plan.UndoOf,
                    now = nowUtc.Ticks,
                },
                transaction, cancellationToken: ct)).ConfigureAwait(false);

            // The time makes the folder unique even if the index was deleted and ids start over at 1.
            var trashFolder = Path.Combine(trashRoot, $"{id}-{nowUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}");

            // Passing a list makes Dapper run the INSERT once per step, inside the same transaction.
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO operation_steps (operation_id, seq, action, source_path, target_path, status)
                VALUES (@id, @seq, @action, @source, @target, @status)
                """,
                plan.Steps.Select((step, seq) => new
                {
                    id,
                    seq,
                    action = step.Action.ToString(),
                    source = step.Source,
                    target = step.Action == StepAction.Trash ? Path.Combine(trashFolder, step.Source) : step.Target,
                    status = nameof(StepStatus.Planned),
                }),
                transaction, cancellationToken: ct)).ConfigureAwait(false);

            transaction.Commit();
            return id;
        }, ct);

    public Task<OperationRecord?> GetAsync(long id, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var row = await connection.QuerySingleOrDefaultAsync<OperationRow>(new CommandDefinition(
                $"SELECT {OperationColumns} FROM operations o WHERE o.id = @id", new { id }, cancellationToken: ct)).ConfigureAwait(false);
            return row?.ToRecord();
        }, ct);

    /// <summary>The library's batches, newest first.</summary>
    public Task<IReadOnlyList<OperationRecord>> ListAsync(long libraryId, int limit = 200, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<OperationRow>(new CommandDefinition(
                $"SELECT {OperationColumns} FROM operations o WHERE o.library_id = @libraryId ORDER BY o.id DESC LIMIT @limit",
                new { libraryId, limit }, cancellationToken: ct)).ConfigureAwait(false);
            return (IReadOnlyList<OperationRecord>)[.. rows.Select(r => r.ToRecord())];
        }, ct);

    /// <summary>Batches that need a decision (interrupted, failed, or a roll back that didn't finish), oldest first.</summary>
    public Task<IReadOnlyList<OperationRecord>> ListNeedingAttentionAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<OperationRow>(new CommandDefinition(
                $"""
                SELECT {OperationColumns} FROM operations o
                WHERE o.library_id = @libraryId AND o.status IN ('Running', 'Failed', 'RollingBack')
                ORDER BY o.id
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);
            return (IReadOnlyList<OperationRecord>)[.. rows.Select(r => r.ToRecord())];
        }, ct);

    public Task<IReadOnlyList<JournalStep>> GetStepsAsync(long operationId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<StepRow>(new CommandDefinition(
                """
                SELECT id AS Id, seq AS Seq, action AS Action, source_path AS Source, target_path AS Target,
                       status AS Status, error AS Error
                FROM operation_steps WHERE operation_id = @operationId ORDER BY seq
                """,
                new { operationId }, cancellationToken: ct)).ConfigureAwait(false);
            return (IReadOnlyList<JournalStep>)[.. rows.Select(r => r.ToStep())];
        }, ct);

    internal Task SetStatusAsync(long id, OperationStatus status, DateTime nowUtc, CancellationToken ct) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE operations SET status = @status,
                finished_utc = CASE WHEN @finished THEN @now ELSE NULL END
            WHERE id = @id
            """,
            new
            {
                id,
                status = status.ToString(),
                finished = status is OperationStatus.Done or OperationStatus.RolledBack or OperationStatus.Abandoned,
                now = nowUtc.Ticks,
            },
            cancellationToken: ct)), ct);

    /// <summary>
    /// Records a step's new status. When it is a change on disk (<see cref="StepStatus.Done"/>, or
    /// <see cref="StepStatus.RolledBack"/> for its inverse), the index is updated in the same transaction.
    /// </summary>
    internal Task MarkStepAsync(
        long libraryId, long stepId, StepStatus status, string? error, PlannedStep? change, DateTime nowUtc, CancellationToken ct) =>
        database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            await connection.ExecuteAsync(new CommandDefinition(
                """
                UPDATE operation_steps SET status = @status, error = @error,
                    done_utc = CASE WHEN @status = 'Done' THEN @now ELSE done_utc END
                WHERE id = @stepId
                """,
                new { stepId, status = status.ToString(), error, now = nowUtc.Ticks },
                transaction, cancellationToken: ct)).ConfigureAwait(false);

            if (change is not null)
            {
                await IndexSync.ApplyAsync(connection, transaction, libraryId, change.Action, change.Source, change.Target, nowUtc, ct).ConfigureAwait(false);
            }

            transaction.Commit();
            return 0;
        }, ct);

    /// <summary>Stores why a step couldn't be done (or undone) without changing its status.</summary>
    internal Task SetStepErrorAsync(long stepId, string error, CancellationToken ct) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            "UPDATE operation_steps SET error = @error WHERE id = @stepId", new { stepId, error }, cancellationToken: ct)), ct);

    private static TEnum Parse<TEnum>(string value)
        where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value, out var parsed)
            ? parsed
            : throw new InvalidOperationException($"Unknown {typeof(TEnum).Name} '{value}' in the journal (written by a newer app version?).");

    // Classes rather than positional records: the subqueries are aggregates (see FileRepository.CountRow).
    private sealed class OperationRow
    {
        public long Id { get; init; }
        public long LibraryId { get; init; }
        public string Kind { get; init; } = "";
        public string Description { get; init; } = "";
        public string Status { get; init; } = "";
        public long? UndoOf { get; init; }
        public long CreatedUtc { get; init; }
        public long? FinishedUtc { get; init; }
        public long Files { get; init; }
        public long? UndoneBy { get; init; }

        public OperationRecord ToRecord() => new(
            Id, LibraryId, Parse<OperationKind>(Kind), Description, Parse<OperationStatus>(Status), UndoOf,
            new DateTime(CreatedUtc, DateTimeKind.Utc), FinishedUtc is { } f ? new DateTime(f, DateTimeKind.Utc) : null,
            (int)Files, UndoneBy);
    }

    private sealed record StepRow(long Id, long Seq, string Action, string Source, string? Target, string Status, string? Error)
    {
        public JournalStep ToStep() => new(Id, (int)Seq, Parse<StepAction>(Action), Source, Target, Parse<StepStatus>(Status), Error);
    }
}
