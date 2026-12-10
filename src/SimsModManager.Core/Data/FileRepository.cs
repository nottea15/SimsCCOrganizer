using Dapper;
using Microsoft.Data.Sqlite;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Packages;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Data;

/// <summary>
/// The <c>files</c> and <c>resources</c> tables: saving scan results and querying the library.
/// Writes go in batched transactions: SQLite commits are expensive (each one syncs the disk), so 500 rows
/// per transaction is orders of magnitude faster than one transaction per row.
/// </summary>
public sealed class FileRepository(Database database)
{
    public const int BatchSize = 500;

    private const string FileColumns = """
        f.id AS Id, f.relative_path AS RelativePath, f.size_bytes AS SizeBytes, f.last_write_utc AS LastWriteUtc,
        f.kind AS Kind, f.depth AS Depth, f.content_hash AS ContentHash, f.category AS Category,
        f.cas_subcategory AS CasSubcategory, f.hints AS Hints, f.problems AS Problems, f.error AS Error,
        f.creator_id AS CreatorId, f.first_seen_utc AS FirstSeenUtc, f.disabled AS Disabled,
        f.zone_host_url AS ZoneHostUrl, f.zone_referrer_url AS ZoneReferrerUrl
        """;

    private const string UpsertFileSql = """
        INSERT INTO files (library_id, relative_path, path_key, disabled, size_bytes, last_write_utc, kind, depth, content_hash,
                           category, cas_subcategory, hints, problems, error, resource_count, script_modules,
                           zone_host_url, zone_referrer_url, first_seen_utc, last_seen_utc, removed_utc)
        VALUES (@libraryId, @path, @key, @disabled, @size, @mtime, @kind, @depth, @hash,
                @category, @subcategory, @hints, @problems, @error, @resources, @modules,
                @zoneHost, @zoneReferrer, @seen, @seen, NULL)
        ON CONFLICT (library_id, disabled, path_key) DO UPDATE SET
            relative_path = excluded.relative_path, size_bytes = excluded.size_bytes,
            last_write_utc = excluded.last_write_utc, kind = excluded.kind, depth = excluded.depth,
            content_hash = excluded.content_hash, category = excluded.category,
            cas_subcategory = excluded.cas_subcategory, hints = excluded.hints, problems = excluded.problems,
            error = excluded.error, resource_count = excluded.resource_count,
            script_modules = excluded.script_modules, zone_host_url = excluded.zone_host_url,
            zone_referrer_url = excluded.zone_referrer_url, last_seen_utc = excluded.last_seen_utc, removed_utc = NULL
        RETURNING id
        """;

    /// <summary>
    /// Every file ever seen in the library (including removed ones), keyed by folder and <see cref="IdentityKey"/>
    /// of the relative path. The keys are unique in the DB, and ordinal equality is all that's needed on top.
    /// </summary>
    internal Task<Dictionary<FileKey, KnownFile>> GetKnownAsync(long libraryId, CancellationToken ct) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<KnownRow>(new CommandDefinition(
                """
                SELECT path_key AS PathKey, size_bytes AS SizeBytes, last_write_utc AS LastWriteUtc,
                       content_hash AS ContentHash, problems AS Problems, disabled AS Disabled
                FROM files WHERE library_id = @libraryId
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);

            return rows.ToDictionary(
                r => new FileKey(r.Disabled != 0, r.PathKey),
                r => new KnownFile(r.SizeBytes, new DateTime(r.LastWriteUtc, DateTimeKind.Utc), r.ContentHash, (FileProblems)r.Problems));
        }, ct);

    /// <summary>Inserts or updates freshly inspected files and replaces their resource lists.</summary>
    public Task<int> SaveInspectedAsync(long libraryId, IReadOnlyList<ModFile> files, DateTime seenUtc, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            foreach (var batch in files.Chunk(BatchSize))
            {
                ct.ThrowIfCancellationRequested();
                using var transaction = connection.BeginTransaction();

                // A prepared command reused for every row: compiled once, only the parameter values change.
                // This is plain ADO.NET (the JDBC equivalent); Dapper would rebuild parameters per row.
                using var insertResource = connection.CreateCommand();
                insertResource.Transaction = transaction;
                insertResource.CommandText = "INSERT OR IGNORE INTO resources (file_id, type, grp, instance) VALUES ($file, $type, $grp, $instance)";
                var fileId = insertResource.Parameters.Add("$file", SqliteType.Integer);
                var type = insertResource.Parameters.Add("$type", SqliteType.Integer);
                var group = insertResource.Parameters.Add("$grp", SqliteType.Integer);
                var instance = insertResource.Parameters.Add("$instance", SqliteType.Integer);
                insertResource.Prepare();

                foreach (var file in batch)
                {
                    var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                        UpsertFileSql, ToParameters(libraryId, file, seenUtc), transaction, cancellationToken: ct)).ConfigureAwait(false);

                    await connection.ExecuteAsync(new CommandDefinition(
                        "DELETE FROM resources WHERE file_id = @id", new { id }, transaction, cancellationToken: ct)).ConfigureAwait(false);

                    foreach (var key in file.Package?.Keys ?? [])
                    {
                        fileId.Value = id;
                        type.Value = (long)key.Type;
                        group.Value = (long)key.Group;
                        instance.Value = unchecked((long)key.Instance); // same 64 bits; read back with the reverse cast
                        await insertResource.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }
                }

                transaction.Commit();
            }

            return files.Count;
        }, ct);

    /// <summary>
    /// Marks unchanged files as seen in this scan (and un-removes them if they came back). Also stores the
    /// path's current casing, so renaming "hair" to "Hair" shows up even though the file wasn't re-inspected.
    /// </summary>
    public Task<int> TouchAsync(long libraryId, IReadOnlyList<ModPath> paths, DateTime seenUtc, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var seen = seenUtc.Ticks;
            var updated = 0;
            foreach (var batch in paths.Chunk(BatchSize))
            {
                ct.ThrowIfCancellationRequested();
                using var transaction = connection.BeginTransaction();

                // Passing a list as the parameter makes Dapper run the statement once per element.
                updated += await connection.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE files SET relative_path = @path, last_seen_utc = @seen, removed_utc = NULL
                    WHERE library_id = @libraryId AND disabled = @disabled AND path_key = @key
                    """,
                    batch.Select(p => new { libraryId, seen, path = p.RelativePath, disabled = p.Disabled, key = IdentityKey.Of(p.RelativePath) }),
                    transaction, cancellationToken: ct)).ConfigureAwait(false);

                transaction.Commit();
            }

            return updated;
        }, ct);

    /// <summary>Soft-removes files that weren't seen in the scan that started at <paramref name="scanUtc"/>.</summary>
    public Task<int> MarkMissingAsRemovedAsync(long libraryId, DateTime scanUtc, CancellationToken ct = default) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE files SET removed_utc = @scan
            WHERE library_id = @libraryId AND last_seen_utc < @scan AND removed_utc IS NULL
            """,
            new { libraryId, scan = scanUtc.Ticks }, cancellationToken: ct)), ct);

    public Task<IReadOnlyList<IndexedFile>> QueryAsync(long libraryId, FileQuery query, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<FileRow>(new CommandDefinition(
                $"""
                SELECT {FileColumns} FROM files f
                WHERE f.library_id = @libraryId AND f.removed_utc IS NULL
                  AND (@category IS NULL OR f.category = @category)
                  AND (@subcategory IS NULL OR f.cas_subcategory = @subcategory)
                  AND (@creatorId IS NULL OR f.creator_id = @creatorId)
                  AND (@search IS NULL OR f.path_key LIKE '%' || @search || '%' ESCAPE '\')
                  AND (@problem = 0 OR (f.problems & @problem) <> 0)
                ORDER BY f.path_key
                LIMIT @limit OFFSET @offset
                """,
                new
                {
                    libraryId,
                    category = query.Category?.ToString(),
                    subcategory = query.CasSubcategory?.ToString(),
                    creatorId = query.CreatorId,
                    search = EscapeLike(query.Search is null ? null : IdentityKey.Of(query.Search)), // keys are upper-case
                    problem = (long)query.AnyProblem,
                    limit = query.Limit,
                    offset = query.Offset,
                },
                cancellationToken: ct)).ConfigureAwait(false);

            return (IReadOnlyList<IndexedFile>)[.. rows.Select(r => r.ToIndexedFile())];
        }, ct);

    /// <summary>
    /// Every live file in the library, ordered by path. The library view loads them all at once and filters,
    /// groups and sorts in memory: 20k rows is a few MB and milliseconds, and in-memory filtering keeps typing in the
    /// search box instant.
    /// </summary>
    public Task<IReadOnlyList<IndexedFile>> ListAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<FileRow>(new CommandDefinition(
                $"""
                SELECT {FileColumns} FROM files f
                WHERE f.library_id = @libraryId AND f.removed_utc IS NULL
                ORDER BY f.path_key
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);

            return (IReadOnlyList<IndexedFile>)[.. rows.Select(r => r.ToIndexedFile())];
        }, ct);

    /// <summary>Resource counts per type for one file, most common first. Empty for files that aren't packages.</summary>
    public Task<IReadOnlyList<ResourceTypeCount>> GetResourceTypeCountsAsync(long fileId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<TypeCountRow>(new CommandDefinition(
                """
                SELECT type AS Type, COUNT(*) AS Count FROM resources
                WHERE file_id = @fileId
                GROUP BY type
                ORDER BY COUNT(*) DESC, type
                """,
                new { fileId }, cancellationToken: ct)).ConfigureAwait(false);

            return (IReadOnlyList<ResourceTypeCount>)[.. rows.Select(r => new ResourceTypeCount((uint)r.Type, (int)r.Count))];
        }, ct);

    public Task<IReadOnlyList<CategoryCount>> GetCategoryCountsAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<CountRow>(new CommandDefinition(
                """
                SELECT category AS Category, cas_subcategory AS CasSubcategory, COUNT(*) AS Files, SUM(size_bytes) AS SizeBytes
                FROM files WHERE library_id = @libraryId AND removed_utc IS NULL
                GROUP BY category, cas_subcategory
                ORDER BY COUNT(*) DESC
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);

            return (IReadOnlyList<CategoryCount>)[.. rows.Select(r => new CategoryCount(
                ParseEnum(r.Category, Category.Unknown), ParseNullableEnum<CasSubcategory>(r.CasSubcategory), (int)r.Files, r.SizeBytes))];
        }, ct);

    /// <summary>Groups of identical live files, most wasted space first.</summary>
    public Task<IReadOnlyList<LibraryDuplicateGroup>> GetDuplicatesAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<FileRow>(new CommandDefinition(
                $"""
                SELECT {FileColumns} FROM files f
                WHERE f.library_id = @libraryId AND f.removed_utc IS NULL AND f.size_bytes > 0
                  AND (f.content_hash, f.size_bytes) IN (
                      SELECT content_hash, size_bytes FROM files
                      WHERE library_id = @libraryId AND removed_utc IS NULL AND content_hash IS NOT NULL AND size_bytes > 0
                      GROUP BY content_hash, size_bytes
                      HAVING COUNT(*) > 1)
                ORDER BY f.path_key
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);

            return (IReadOnlyList<LibraryDuplicateGroup>)[.. rows
                .Select(r => r.ToIndexedFile())
                .GroupBy(f => (Hash: f.ContentHash ?? "", f.SizeBytes)) // never null here: the SQL filters them out
                .Select(g => new LibraryDuplicateGroup(g.Key.Hash, g.Key.SizeBytes, [.. g]))
                .OrderByDescending(g => g.SizeBytes * (g.Files.Count - 1))];
        }, ct);

    /// <summary>
    /// Live packages (enabled or disabled) that hold exactly the same set of resource keys, grouped: the raw material
    /// for "same item, different version" (<see cref="Duplicates.DuplicateFinder"/>). Groups can include identical
    /// copies; the finder decides what they are. Tool metadata (<see cref="ResourceTypes.S4sMergedPackageManifest"/>)
    /// doesn't count: it says nothing about the item.
    /// </summary>
    /// <remarks>
    /// SQL narrows the candidates cheaply (same count and the same sums of types, groups and instances); the exact key
    /// lists of those few are then compared here. TOTAL() is a float sum, so it can't overflow, and a rounding clash
    /// only adds a candidate that the exact check drops.
    /// </remarks>
    public Task<IReadOnlyList<IReadOnlyList<IndexedFile>>> GetSameResourceGroupsAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            const string Candidates = """
                WITH live AS (
                    SELECT id FROM files
                    WHERE library_id = @libraryId AND removed_utc IS NULL AND kind = 'Package'
                      AND content_hash IS NOT NULL AND size_bytes > 0
                ),
                sig AS (
                    SELECT r.file_id, COUNT(*) AS n, TOTAL(r.type) AS st, TOTAL(r.grp) AS sg, TOTAL(r.instance) AS si
                    FROM resources r JOIN live l ON l.id = r.file_id
                    WHERE r.type <> @manifest
                    GROUP BY r.file_id
                ),
                shared AS (SELECT n, st, sg, si FROM sig GROUP BY n, st, sg, si HAVING COUNT(*) > 1)
                SELECT s.file_id FROM sig s JOIN shared USING (n, st, sg, si)
                """;
            var parameters = new { libraryId, manifest = (long)ResourceTypes.S4sMergedPackageManifest };

            var rows = await connection.QueryAsync<FileRow>(new CommandDefinition(
                $"SELECT {FileColumns} FROM files f WHERE f.id IN ({Candidates})",
                parameters, cancellationToken: ct)).ConfigureAwait(false);
            var candidates = rows.Select(r => r.ToIndexedFile()).ToDictionary(f => f.Id);
            if (candidates.Count == 0)
            {
                return (IReadOnlyList<IReadOnlyList<IndexedFile>>)[];
            }

            var keys = await connection.QueryAsync<FileTgiRow>(new CommandDefinition(
                $"""
                SELECT file_id AS FileId, type AS Type, grp AS Grp, instance AS Instance FROM resources
                WHERE type <> @manifest AND file_id IN ({Candidates})
                ORDER BY file_id, type, grp, instance
                """,
                parameters, cancellationToken: ct)).ConfigureAwait(false);

            // The ordered key list, as text, is the exact signature.
            var signatures = keys
                .GroupBy(k => k.FileId)
                .ToDictionary(g => g.Key, g => string.Join(';', g.Select(k => $"{k.Type:X}:{k.Grp:X}:{k.Instance:X}")));

            return (IReadOnlyList<IReadOnlyList<IndexedFile>>)[.. candidates.Values
                .Where(f => signatures.ContainsKey(f.Id))
                .GroupBy(f => signatures[f.Id], StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => (IReadOnlyList<IndexedFile>)[.. g.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)])];
        }, ct);

    /// <summary>
    /// Same TGI in two or more live, loadable packages whose contents differ. <see cref="ResourceTypes.IgnoredForConflicts"/>
    /// (string tables, tool metadata) are skipped, and too-deep or disabled packages can't conflict because the game never loads them. Mirrors
    /// <see cref="ModScanner"/>'s in-memory rules.
    /// </summary>
    public Task<IReadOnlyList<LibraryConflict>> GetConflictsAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<TgiRow, FileRow, (TgiRow Key, FileRow File)>(new CommandDefinition(
                $"""
                WITH live AS (
                    SELECT id, content_hash FROM files
                    WHERE library_id = @libraryId AND removed_utc IS NULL AND disabled = 0 AND (problems & @tooDeep) = 0
                ),
                contested AS (
                    SELECT r.type, r.grp, r.instance FROM resources r JOIN live l ON l.id = r.file_id
                    WHERE r.type NOT IN @ignoredTypes
                    GROUP BY r.type, r.grp, r.instance
                    -- a conflict unless every copy is known to be byte-identical (an unknown hash proves nothing)
                    HAVING COUNT(*) > 1 AND (COUNT(DISTINCT l.content_hash) > 1 OR COUNT(l.content_hash) < COUNT(*))
                )
                SELECT r.type AS Type, r.grp AS Grp, r.instance AS Instance, {FileColumns}
                FROM contested c
                JOIN resources r ON r.type = c.type AND r.grp = c.grp AND r.instance = c.instance
                JOIN live l ON l.id = r.file_id
                JOIN files f ON f.id = r.file_id
                ORDER BY r.type, r.grp, r.instance, f.path_key
                """,
                new
                {
                    libraryId,
                    tooDeep = (long)FileProblems.PackageTooDeep,
                    // Dapper expands a list parameter into "(@ignoredTypes1, @ignoredTypes2, …)".
                    ignoredTypes = ResourceTypes.IgnoredForConflicts.Select(t => (long)t).ToArray(),
                },
                cancellationToken: ct),
                (key, file) => (key, file),
                splitOn: "Id").ConfigureAwait(false);

            return (IReadOnlyList<LibraryConflict>)[.. rows
                .GroupBy(r => r.Key)
                .Select(g => new LibraryConflict(
                    new Tgi((uint)g.Key.Type, (uint)g.Key.Grp, unchecked((ulong)g.Key.Instance)),
                    [.. g.Select(x => x.File.ToIndexedFile())]))
                .OrderByDescending(c => c.Files.Count)];
        }, ct);

    private static object ToParameters(long libraryId, ModFile file, DateTime seenUtc) => new
    {
        libraryId,
        path = file.RelativePath,
        key = IdentityKey.Of(file.RelativePath),
        disabled = file.Disabled,
        size = file.SizeBytes,
        mtime = file.LastWriteUtc.Ticks,
        kind = file.Kind.ToString(),
        depth = file.Depth,
        hash = file.ContentHash,
        category = file.Classification.Category.ToString(),
        subcategory = file.Classification.CasSubcategory?.ToString(),
        hints = (long)file.Classification.Hints,
        problems = (long)file.Problems,
        error = file.Error,
        resources = file.Package?.ResourceCount,
        modules = file.Script is null ? null : string.Join(',', file.Script.TopLevelModules),
        zoneHost = file.Zone?.HostUrl,
        zoneReferrer = file.Zone?.ReferrerUrl,
        seen = seenUtc.Ticks,
    };

    /// <summary>Makes user input safe inside LIKE: '%' and '_' are wildcards there, so escape them with '\'.</summary>
    private static string? EscapeLike(string? text) =>
        string.IsNullOrEmpty(text) ? null : text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    // Enum names come from our own writes, but a DB touched by a newer app version could hold unknown names.
    private static TEnum ParseEnum<TEnum>(string value, TEnum fallback)
        where TEnum : struct, Enum => Enum.TryParse<TEnum>(value, out var parsed) ? parsed : fallback;

    private static TEnum? ParseNullableEnum<TEnum>(string? value)
        where TEnum : struct, Enum => value is not null && Enum.TryParse<TEnum>(value, out var parsed) ? parsed : null;

    // Raw rows mirror SQLite's column types exactly (INTEGER → long, TEXT → string): Dapper maps a row onto a
    // record's constructor only when names, order and types all match.
    private sealed record KnownRow(string PathKey, long SizeBytes, long LastWriteUtc, string? ContentHash, long Problems, long Disabled);

    // Rows with aggregate columns (COUNT, SUM) are classes with settable properties, not positional records: when a
    // query returns no rows, SQLite can't report an aggregate's type, and Dapper then can't match a constructor's
    // parameter types and throws. Property mapping goes by name and only converts values when there are rows.
    private sealed class CountRow
    {
        public string Category { get; init; } = "";
        public string? CasSubcategory { get; init; }
        public long Files { get; init; }
        public long SizeBytes { get; init; }
    }

    private sealed class TypeCountRow
    {
        public long Type { get; init; }
        public long Count { get; init; }
    }

    private sealed record TgiRow(long Type, long Grp, long Instance);

    private sealed record FileTgiRow(long FileId, long Type, long Grp, long Instance);

    private sealed record FileRow(
        long Id, string RelativePath, long SizeBytes, long LastWriteUtc, string Kind, long Depth, string? ContentHash,
        string Category, string? CasSubcategory, long Hints, long Problems, string? Error, long? CreatorId, long FirstSeenUtc, long Disabled,
        string? ZoneHostUrl, string? ZoneReferrerUrl)
    {
        public IndexedFile ToIndexedFile() => new(
            Id, RelativePath, SizeBytes, new DateTime(LastWriteUtc, DateTimeKind.Utc),
            ParseEnum(Kind, FileKind.Other), (int)Depth, ContentHash,
            new FileClassification(ParseEnum(Category, Classification.Category.Unknown), ParseNullableEnum<CasSubcategory>(CasSubcategory), (ClassificationHints)Hints),
            (FileProblems)Problems, Error, CreatorId, new DateTime(FirstSeenUtc, DateTimeKind.Utc), Disabled != 0,
            ZoneHostUrl is null && ZoneReferrerUrl is null ? null : new ZoneInfo(ZoneHostUrl, ZoneReferrerUrl));
    }
}
