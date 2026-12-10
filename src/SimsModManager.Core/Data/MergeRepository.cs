using Dapper;

namespace SimsModManager.Core.Data;

/// <summary>The <c>merges</c> and <c>merge_files</c> tables: what each merge combined, so it can be taken apart again.</summary>
public sealed class MergeRepository(Database database)
{
    /// <summary>Stores a merge before its batch runs (so a crash mid-batch still knows the archive); returns its id.</summary>
    public Task<long> AddAsync(long libraryId, MergeRecord merge, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(merge);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                """
                INSERT INTO merges (library_id, merge_key, operation_id, merged_path, merged_hash, merged_size, created_utc)
                VALUES (@libraryId, @Key, @OperationId, @MergedPath, @MergedHash, @MergedSize, @created)
                RETURNING id
                """,
                new { libraryId, merge.Key, merge.OperationId, merge.MergedPath, merge.MergedHash, merge.MergedSize, created = merge.CreatedUtc.Ticks },
                transaction, cancellationToken: ct)).ConfigureAwait(false);

            foreach (var file in merge.Files)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO merge_files (merge_id, relative_path, content_hash, size_bytes)
                    VALUES (@id, @RelativePath, @ContentHash, @SizeBytes)
                    """,
                    new { id, file.RelativePath, file.ContentHash, file.SizeBytes }, transaction, cancellationToken: ct)).ConfigureAwait(false);
            }

            transaction.Commit();
            return id;
        }, ct);
    }

    public Task SetOperationAsync(long mergeId, long operationId, CancellationToken ct = default) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            "UPDATE merges SET operation_id = @operationId WHERE id = @mergeId",
            new { mergeId, operationId }, cancellationToken: ct)), ct);

    /// <summary>Forgets a merge whose batch never started (refused): nothing on disk refers to it.</summary>
    public Task RemoveAsync(long mergeId, CancellationToken ct = default) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM merges WHERE id = @mergeId", new { mergeId }, cancellationToken: ct)), ct);

    /// <summary>
    /// The library's live merges, newest first: those whose Merge batch finished and wasn't undone, and that weren't
    /// unmerged since (an Unmerge batch moves files out of <c>&lt;key&gt;\restore-…</c>; an undone one doesn't count). The batch is found
    /// by its first step (the move of <c>&lt;merges&gt;\&lt;key&gt;\merged.package</c> into Mods), which the journal stores in the same
    /// transaction as the batch, so a crash between recording the merge and running it can't leave a merge that looks
    /// live without one (or one that ran but looks unrecorded). A merge that was refused, rolled back, left part-way or
    /// undone is not listed: its file, if any, is an ordinary package.
    /// </summary>
    public Task<IReadOnlyList<MergeRecord>> ListAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var merges = await connection.QueryAsync<MergeRow>(new CommandDefinition(
                """
                SELECT m.id AS Id, m.merge_key AS MergeKey, o.id AS OperationId, m.merged_path AS MergedPath,
                       m.merged_hash AS MergedHash, m.merged_size AS MergedSize, m.created_utc AS CreatedUtc
                FROM merges m
                JOIN operations o ON o.id = (
                    SELECT so.id FROM operations so JOIN operation_steps s ON s.operation_id = so.id AND s.seq = 0
                    WHERE so.library_id = m.library_id AND so.kind = 'Merge'
                      AND s.action = 'Move' AND s.source_path LIKE '%\' || m.merge_key || '\merged.package'
                    ORDER BY so.id DESC LIMIT 1)
                WHERE m.library_id = @libraryId AND o.status = 'Done'
                  AND NOT EXISTS (SELECT 1 FROM operations u WHERE u.undo_of = o.id AND u.status IN ('Done', 'Running', 'Failed', 'RollingBack'))
                  -- Unmerged (or part-way, or kept part-way): out, unless that unmerge was undone.
                  AND NOT EXISTS (
                      SELECT 1 FROM operations x JOIN operation_steps xs ON xs.operation_id = x.id
                      WHERE x.library_id = m.library_id AND x.kind = 'Unmerge'
                        AND x.status IN ('Done', 'Running', 'Failed', 'RollingBack', 'Abandoned')
                        AND xs.source_path LIKE '%\' || m.merge_key || '\restore-%'
                        AND NOT EXISTS (SELECT 1 FROM operations xu WHERE xu.undo_of = x.id AND xu.status IN ('Done', 'Running', 'Failed', 'RollingBack')))
                ORDER BY m.id DESC
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);
            var files = (await connection.QueryAsync<FileRow>(new CommandDefinition(
                """
                SELECT mf.merge_id AS MergeId, mf.relative_path AS RelativePath, mf.content_hash AS ContentHash, mf.size_bytes AS SizeBytes
                FROM merge_files mf JOIN merges m ON m.id = mf.merge_id
                WHERE m.library_id = @libraryId ORDER BY mf.relative_path
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false)).ToLookup(f => f.MergeId);

            return (IReadOnlyList<MergeRecord>)
            [
                .. merges.Select(m => new MergeRecord(
                    m.Id, m.MergeKey, m.OperationId, m.MergedPath, m.MergedHash, m.MergedSize,
                    new DateTime(m.CreatedUtc, DateTimeKind.Utc),
                    [.. files[m.Id].Select(f => new MergeFileRecord(f.RelativePath, f.ContentHash, f.SizeBytes))])),
            ];
        }, ct);

    private sealed record MergeRow(long Id, string MergeKey, long? OperationId, string MergedPath, string MergedHash, long MergedSize, long CreatedUtc);

    private sealed record FileRow(long MergeId, string RelativePath, string ContentHash, long SizeBytes);
}
