using Dapper;
using Microsoft.Data.Sqlite;
using SimsModManager.Core.Files;
using SimsModManager.Core.Game;
using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Data;

/// <summary>
/// Keeps the <c>files</c> index in step with a journal step that just succeeded, inside the same transaction that
/// marks the step done: a crash can't leave a moved file and a stale row behind. Updating the row (instead of
/// letting the next scan find "one file gone, one new file") keeps its id, so tags, the creator and the
/// "date added" survive a disable/enable round trip.
/// </summary>
internal static class IndexSync
{
    /// <summary>Applies the effect of <paramref name="action"/> from <paramref name="source"/> to <paramref name="target"/>.</summary>
    public static async Task ApplyAsync(
        SqliteConnection connection, SqliteTransaction transaction, long libraryId,
        StepAction action, string source, string? target, DateTime nowUtc, CancellationToken ct)
    {
        if (action is not (StepAction.Move or StepAction.Trash) || target is null)
        {
            return; // directories aren't indexed
        }

        var fromIndexed = GamePaths.TrySplitIndexed(source, out var fromPath, out var fromDisabled);
        var toIndexed = GamePaths.TrySplitIndexed(target, out var toPath, out var toDisabled);

        if (fromIndexed && toIndexed)
        {
            await MoveRowAsync(connection, transaction, libraryId, new ModPath(fromPath, fromDisabled), new ModPath(toPath, toDisabled), ct).ConfigureAwait(false);
        }
        else if (fromIndexed)
        {
            // Into the trash: soft-remove, like a scan would. The row keeps its path, so a restore finds it again.
            await connection.ExecuteAsync(new CommandDefinition(
                """
                UPDATE files SET removed_utc = @now
                WHERE library_id = @libraryId AND disabled = @disabled AND path_key = @key AND removed_utc IS NULL
                """,
                new { libraryId, now = nowUtc.Ticks, disabled = fromDisabled, key = IdentityKey.Of(fromPath) },
                transaction, cancellationToken: ct)).ConfigureAwait(false);
        }
        else if (toIndexed)
        {
            // Back from the trash: the soft-removed row at that path comes back to life.
            await connection.ExecuteAsync(new CommandDefinition(
                """
                UPDATE files SET removed_utc = NULL, last_seen_utc = @now
                WHERE library_id = @libraryId AND disabled = @disabled AND path_key = @key
                """,
                new { libraryId, now = nowUtc.Ticks, disabled = toDisabled, key = IdentityKey.Of(toPath) },
                transaction, cancellationToken: ct)).ConfigureAwait(false);
        }
    }

    private static async Task MoveRowAsync(
        SqliteConnection connection, SqliteTransaction transaction, long libraryId, ModPath from, ModPath to, CancellationToken ct)
    {
        var row = await connection.QuerySingleOrDefaultAsync<MovedRow>(new CommandDefinition(
            """
            SELECT f.id AS Id, f.kind AS Kind, f.problems AS Problems, l.max_package_depth AS MaxPackageDepth
            FROM files f JOIN libraries l ON l.id = f.library_id
            WHERE f.library_id = @libraryId AND f.disabled = @disabled AND f.path_key = @key
            """,
            new { libraryId, disabled = from.Disabled, key = IdentityKey.Of(from.RelativePath) },
            transaction, cancellationToken: ct)).ConfigureAwait(false);

        if (row is null)
        {
            return; // not indexed (yet), or already moved by an earlier attempt: the next scan has it
        }

        var toKey = IdentityKey.Of(to.RelativePath);

        // The file now at the target is the one we moved; a row already there is stale (a file that was removed,
        // or the index is behind). The moved file's identity wins; the stale row and its resources go.
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM files WHERE library_id = @libraryId AND disabled = @disabled AND path_key = @key AND id <> @id",
            new { libraryId, disabled = to.Disabled, key = toKey, id = row.Id }, transaction, cancellationToken: ct)).ConfigureAwait(false);

        var depth = to.RelativePath.Count(c => c is '\\' or '/');
        var maxDepth = row.MaxPackageDepth >= 0 ? (int)row.MaxPackageDepth : ResourceCfg.DefaultMaxPackageDepth;
        var kind = Enum.TryParse<FileKind>(row.Kind, out var parsed) ? parsed : FileKind.Other;
        var problems = ((FileProblems)row.Problems & ~ModScanner.Placement)
            | ModScanner.PlacementProblems(kind, depth, maxDepth, to.Disabled);

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE files SET relative_path = @path, path_key = @key, disabled = @disabled, depth = @depth, problems = @problems
            WHERE id = @id
            """,
            new { path = to.RelativePath, key = toKey, disabled = to.Disabled, depth, problems = (long)problems, id = row.Id },
            transaction, cancellationToken: ct)).ConfigureAwait(false);
    }

    private sealed record MovedRow(long Id, string Kind, long Problems, long MaxPackageDepth);
}
