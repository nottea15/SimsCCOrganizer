using Dapper;

namespace SimsModManager.Core.Data;

/// <summary>The <c>libraries</c> table: one row per indexed Sims 4 folder.</summary>
public sealed class LibraryRepository(Database database)
{
    /// <summary>Returns the library for <paramref name="rootPath"/>, creating it (never scanned) if it's new.</summary>
    public Task<LibraryInfo> GetOrCreateAsync(string rootPath, CancellationToken ct = default)
    {
        var root = Normalize(rootPath);
        var key = IdentityKey.Of(root);
        return database.RunAsync(async connection =>
        {
            // max_package_depth -1 / index_version 0 = "never scanned", which forces a full first scan.
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO libraries (root_path, root_key, max_package_depth, index_version) VALUES (@root, @key, -1, 0)
                ON CONFLICT (root_key) DO NOTHING
                """,
                new { root, key }, cancellationToken: ct)).ConfigureAwait(false);

            var row = await connection.QuerySingleAsync<LibraryRow>(new CommandDefinition(
                """
                SELECT id AS Id, root_path AS RootPath, max_package_depth AS MaxPackageDepth,
                       index_version AS IndexVersion, last_scan_utc AS LastScanUtc
                FROM libraries WHERE root_key = @key
                """,
                new { key }, cancellationToken: ct)).ConfigureAwait(false);

            return row.ToLibraryInfo();
        }, ct);
    }

    /// <summary>All libraries, most recently scanned first; never-scanned ones last, newest first.</summary>
    public Task<IReadOnlyList<LibraryInfo>> ListAsync(CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<LibraryRow>(new CommandDefinition(
                """
                SELECT id AS Id, root_path AS RootPath, max_package_depth AS MaxPackageDepth,
                       index_version AS IndexVersion, last_scan_utc AS LastScanUtc
                FROM libraries
                ORDER BY last_scan_utc IS NULL, last_scan_utc DESC, id DESC
                """,
                cancellationToken: ct)).ConfigureAwait(false);

            return (IReadOnlyList<LibraryInfo>)[.. rows.Select(row => row.ToLibraryInfo())];
        }, ct);

    /// <summary>Records what the stored results are based on. Pass a depth of -1 to force a full rescan next time.</summary>
    public Task<int> RecordScanAsync(long libraryId, int maxPackageDepth, int indexVersion, DateTime scanUtc, CancellationToken ct = default) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE libraries SET max_package_depth = @maxPackageDepth, index_version = @indexVersion, last_scan_utc = @scan
            WHERE id = @libraryId
            """,
            new { libraryId, maxPackageDepth, indexVersion, scan = scanUtc.Ticks }, cancellationToken: ct)), ct);

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>Raw row: SQLite returns INTEGER as long, so the row type mirrors the column types exactly.</summary>
    private sealed record LibraryRow(long Id, string RootPath, long MaxPackageDepth, long IndexVersion, long? LastScanUtc)
    {
        public LibraryInfo ToLibraryInfo() => new(
            Id, RootPath, (int)MaxPackageDepth, (int)IndexVersion,
            LastScanUtc is { } ticks ? new DateTime(ticks, DateTimeKind.Utc) : null);
    }
}
