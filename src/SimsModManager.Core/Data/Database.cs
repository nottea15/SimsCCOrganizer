using Microsoft.Data.Sqlite;

namespace SimsModManager.Core.Data;

/// <summary>
/// The local SQLite index. Owns the connection string, creates/migrates the file, and hands out connections.
/// The path is a constructor parameter so tests and tools can use a temp file (default: <see cref="DefaultPath"/>).
/// </summary>
/// <remarks>
/// Threading: Microsoft.Data.Sqlite's *Async methods actually run synchronously. If a ViewModel awaited them
/// directly, the SQL would execute on the UI thread. <see cref="RunAsync{T}"/> therefore moves every DB call
/// onto the thread pool, so callers can simply <c>await</c> repository methods (CLAUDE.md rule 13).
/// For the same reason, connections, commands and transactions use plain <c>using</c>: their disposal is
/// synchronous, so <c>await using</c> would only add ceremony.
/// </remarks>
public sealed class Database : IDisposable
{
    private readonly string _connectionString;

    public Database(string path)
    {
        FilePath = Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,  // SQLite ignores REFERENCES unless this is on, per connection
            Pooling = true,      // connections are cheap to "open" again; each repository call opens its own
        }.ToString();
    }

    public string FilePath { get; }

    /// <summary>%LocalAppData%\SimsModManager\index.db</summary>
    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.AppDataFolderName, "index.db");

    /// <summary>Creates the file if needed, switches it to WAL, and applies pending migrations. Call once at startup.</summary>
    public Task<int> InitializeAsync(CancellationToken ct = default) =>
        RunAsync(async connection =>
        {
            using (var wal = connection.CreateCommand())
            {
                // WAL: readers don't block the writer and vice versa; the setting is stored in the file.
                wal.CommandText = "PRAGMA journal_mode = WAL;";
                await wal.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            return await Migrations.ApplyAsync(connection, Migrations.LoadEmbedded(), ct).ConfigureAwait(false);
        }, ct);

    /// <summary>Runs <paramref name="work"/> on the thread pool with an open connection, then closes it.</summary>
    internal Task<T> RunAsync<T>(Func<SqliteConnection, Task<T>> work, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (directory is not null)
            {
                Directory.CreateDirectory(directory);
            }

            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            using (var pragma = connection.CreateCommand())
            {
                // In WAL mode NORMAL is still crash-safe (a power cut can lose the last commit, never corrupt
                // the file) and avoids a disk flush on every commit.
                pragma.CommandText = "PRAGMA synchronous = NORMAL;";
                await pragma.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            return await work(connection).ConfigureAwait(false);
        }, ct);

    /// <summary>
    /// Pooled connections keep the file open after use. Clearing this file's pool releases it (tests need that
    /// to delete their temp DB; the app does it on exit). Only idle connections are closed, so this is safe.
    /// </summary>
    public void Dispose()
    {
        using var connection = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(connection);
    }
}
