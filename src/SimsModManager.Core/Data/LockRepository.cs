using Dapper;
using SimsModManager.Core.Locking;

namespace SimsModManager.Core.Data;

/// <summary>
/// The <c>locked_folders</c> and <c>locked_files</c> tables. Locking changes no files, so it isn't journaled: each
/// call reports what it really changed, which is exactly what the caller's Undo needs to put back.
/// </summary>
public sealed class LockRepository(Database database)
{
    public Task<LockSet> GetAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var folders = await connection.QueryAsync<string>(new CommandDefinition(
                "SELECT relative_path FROM locked_folders WHERE library_id = @libraryId",
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);
            var files = await connection.QueryAsync<long>(new CommandDefinition(
                "SELECT l.file_id FROM locked_files l JOIN files f ON f.id = l.file_id WHERE f.library_id = @libraryId",
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);
            return new LockSet(folders, files);
        }, ct);

    /// <summary>Locks a folder under Mods. False when it was locked already.</summary>
    public Task<bool> LockFolderAsync(long libraryId, string relativePath, DateTime nowUtc, CancellationToken ct = default)
    {
        var path = LockSet.Normalize(relativePath ?? throw new ArgumentNullException(nameof(relativePath)));
        ArgumentException.ThrowIfNullOrEmpty(path, nameof(relativePath)); // Mods itself can't be locked
        return database.RunAsync(async connection => await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO locked_folders (library_id, relative_path, path_key, created_utc) VALUES (@libraryId, @path, @key, @now)
            ON CONFLICT (library_id, path_key) DO NOTHING
            """,
            new { libraryId, path, key = IdentityKey.Of(path), now = nowUtc.Ticks }, cancellationToken: ct)).ConfigureAwait(false) > 0, ct);
    }

    /// <summary>Unlocks a folder (also "Forget it" for a missing one). False when it wasn't locked.</summary>
    public Task<bool> UnlockFolderAsync(long libraryId, string relativePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        return database.RunAsync(async connection => await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM locked_folders WHERE library_id = @libraryId AND path_key = @key",
            new { libraryId, key = IdentityKey.Of(LockSet.Normalize(relativePath)) }, cancellationToken: ct)).ConfigureAwait(false) > 0, ct);
    }

    /// <summary>Locks files on their own. Returns the ids that weren't locked before (what an Undo unlocks again).</summary>
    public Task<IReadOnlyList<long>> LockFilesAsync(IReadOnlyCollection<long> fileIds, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fileIds);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var added = new List<long>();
            foreach (var id in fileIds.Distinct())
            {
                if (await connection.ExecuteAsync(new CommandDefinition(
                        "INSERT INTO locked_files (file_id, created_utc) SELECT id, @now FROM files WHERE id = @id ON CONFLICT (file_id) DO NOTHING",
                        new { id, now = nowUtc.Ticks }, transaction, cancellationToken: ct)).ConfigureAwait(false) > 0)
                {
                    added.Add(id);
                }
            }

            transaction.Commit();
            return (IReadOnlyList<long>)added;
        }, ct);
    }

    /// <summary>Unlocks files. Returns the ids that were locked (what an Undo locks again).</summary>
    public Task<IReadOnlyList<long>> UnlockFilesAsync(IReadOnlyCollection<long> fileIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fileIds);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var removed = new List<long>();
            foreach (var id in fileIds.Distinct())
            {
                if (await connection.ExecuteAsync(new CommandDefinition(
                        "DELETE FROM locked_files WHERE file_id = @id", new { id }, transaction, cancellationToken: ct)).ConfigureAwait(false) > 0)
                {
                    removed.Add(id);
                }
            }

            transaction.Commit();
            return (IReadOnlyList<long>)removed;
        }, ct);
    }
}
