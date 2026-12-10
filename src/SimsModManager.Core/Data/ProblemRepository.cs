using Dapper;

namespace SimsModManager.Core.Data;

/// <summary>The Problems screen's memory: resource conflicts the user marked "Not a problem".</summary>
public sealed class ProblemRepository(Database database)
{
    /// <summary>The <see cref="Problems.ConflictGroup.NamesKey"/>s dismissed in this library.</summary>
    public Task<IReadOnlySet<string>> GetDismissedConflictsAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var keys = await connection.QueryAsync<string>(new CommandDefinition(
                "SELECT names_key FROM dismissed_conflicts WHERE library_id = @libraryId",
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);
            return (IReadOnlySet<string>)keys.ToHashSet(StringComparer.Ordinal);
        }, ct);

    public Task DismissConflictAsync(long libraryId, string namesKey, DateTime nowUtc, CancellationToken ct = default) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO dismissed_conflicts (library_id, names_key, created_utc) VALUES (@libraryId, @namesKey, @now)
            ON CONFLICT (library_id, names_key) DO NOTHING
            """,
            new { libraryId, namesKey, now = nowUtc.Ticks }, cancellationToken: ct)), ct);

    public Task RestoreConflictAsync(long libraryId, string namesKey, CancellationToken ct = default) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM dismissed_conflicts WHERE library_id = @libraryId AND names_key = @namesKey",
            new { libraryId, namesKey }, cancellationToken: ct)), ct);
}
