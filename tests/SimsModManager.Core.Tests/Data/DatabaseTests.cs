using Microsoft.Data.Sqlite;
using SimsModManager.Core.Data;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Data;

public sealed class DatabaseTests
{
    /// <summary>A version after every real migration, for the test-only ones below.</summary>
    private static readonly int NextVersion = Migrations.LoadEmbedded()[^1].Version + 1;

    [Fact]
    public async Task Initialize_CreatesSchema_AndIsIdempotent()
    {
        using var temp = new TempDirectory();
        using var db = new Database(temp.Combine("sub", "index.db")); // also creates the missing folder

        Assert.Equal(Migrations.LoadEmbedded().Count, await db.InitializeAsync());
        Assert.Equal(0, await db.InitializeAsync()); // second start: nothing pending

        var tables = await db.RunAsync(c => QueryStringsAsync(c, "SELECT name FROM sqlite_master WHERE type = 'table'"), default);
        Assert.Superset(
            new HashSet<string> { "schema_version", "libraries", "files", "resources", "creators", "creator_rules", "tags", "operations", "operation_steps", "ignored_creator_names" },
            tables.ToHashSet());
        Assert.Equal("wal", (await db.RunAsync(c => QueryStringsAsync(c, "PRAGMA journal_mode"), default)).Single());
    }

    [Fact]
    public void EmbeddedMigrations_AreNumberedWithoutGaps()
    {
        var versions = Migrations.LoadEmbedded().Select(m => m.Version).ToList();

        Assert.Equal(Enumerable.Range(1, versions.Count), versions);
    }

    [Fact]
    public async Task DatabaseFromNewerAppVersion_IsRefused()
    {
        using var temp = new TempDirectory();
        using var db = new Database(temp.Combine("index.db"));
        await db.InitializeAsync();
        await db.RunAsync(c => ExecuteAsync(c, "INSERT INTO schema_version VALUES (999, 'Future', 0)"), default);

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.InitializeAsync());
    }

    [Fact]
    public async Task FailedMigration_LeavesNoTrace()
    {
        using var temp = new TempDirectory();
        using var db = new Database(temp.Combine("index.db"));
        Migration[] broken = [new(1, "Good", "CREATE TABLE a (x INTEGER) STRICT;"), new(2, "Bad", "CREATE TABLE b (x INTEGER); NOT VALID SQL;")];

        await Assert.ThrowsAsync<SqliteException>(() => db.RunAsync(c => Migrations.ApplyAsync(c, broken, default), default));

        // Version 1 committed; version 2 rolled back completely, including its first statement.
        Assert.Equal(1, await db.RunAsync(c => Migrations.CurrentVersionAsync(c, default), default));
        var tables = await db.RunAsync(c => QueryStringsAsync(c, "SELECT name FROM sqlite_master WHERE type = 'table'"), default);
        Assert.Contains("a", tables);
        Assert.DoesNotContain("b", tables);
    }

    [Fact]
    public async Task TableRebuildMigration_KeepsChildRows()
    {
        // Regression (review): with foreign keys on, "DROP TABLE files" in a rebuild would cascade-delete every tag.
        using var temp = new TempDirectory();
        using var db = new Database(temp.Combine("index.db"));
        await db.InitializeAsync();
        await db.RunAsync(c => ExecuteAsync(c, """
            INSERT INTO libraries (id, root_path, root_key, max_package_depth, index_version) VALUES (1, 'r', 'R', 5, 1);
            INSERT INTO files (id, library_id, relative_path, path_key, size_bytes, last_write_utc, kind, depth, category, first_seen_utc, last_seen_utc)
                VALUES (7, 1, 'a.package', 'A.PACKAGE', 1, 0, 'Package', 0, 'Unknown', 0, 0);
            INSERT INTO tags (file_id, tag, tag_key) VALUES (7, 'favorite', 'FAVORITE');
            """), default);

        // The standard SQLite "12-step" table rebuild: create new, copy, drop old, rename.
        Migration[] rebuild = [.. Migrations.LoadEmbedded(), new(NextVersion, "RebuildFiles", """
            CREATE TABLE new_files (id INTEGER PRIMARY KEY, library_id INTEGER NOT NULL, relative_path TEXT NOT NULL) STRICT;
            INSERT INTO new_files SELECT id, library_id, relative_path FROM files;
            DROP TABLE files;
            ALTER TABLE new_files RENAME TO files;
            """)];
        await db.RunAsync(c => Migrations.ApplyAsync(c, rebuild, default), default);

        Assert.Equal(["favorite"], await db.RunAsync(c => QueryStringsAsync(c, "SELECT tag FROM tags"), default));

        // And foreign keys are back on for the next user of the pooled connection.
        Assert.Equal(["1"], await db.RunAsync(c => QueryStringsAsync(c, "SELECT CAST(foreign_keys AS TEXT) FROM pragma_foreign_keys"), default));
    }

    [Fact]
    public async Task MigrationBreakingForeignKeys_IsRolledBack()
    {
        using var temp = new TempDirectory();
        using var db = new Database(temp.Combine("index.db"));
        await db.InitializeAsync();
        Migration[] broken = [.. Migrations.LoadEmbedded(), new(NextVersion, "Orphan", "INSERT INTO tags (file_id, tag, tag_key) VALUES (999, 'x', 'X');")];

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.RunAsync(c => Migrations.ApplyAsync(c, broken, default), default));

        Assert.Equal(NextVersion - 1, await db.RunAsync(c => Migrations.CurrentVersionAsync(c, default), default));
        Assert.Empty(await db.RunAsync(c => QueryStringsAsync(c, "SELECT tag FROM tags"), default));
    }

    [Fact]
    public async Task ForeignKeys_AreEnforced()
    {
        using var temp = new TempDirectory();
        using var db = new Database(temp.Combine("index.db"));
        await db.InitializeAsync();

        await Assert.ThrowsAsync<SqliteException>(() => db.RunAsync(
            c => ExecuteAsync(c, "INSERT INTO resources (file_id, type, grp, instance) VALUES (12345, 1, 0, 1)"), default));
    }

    private static async Task<List<string>> QueryStringsAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static async Task<int> ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteNonQueryAsync();
    }
}
