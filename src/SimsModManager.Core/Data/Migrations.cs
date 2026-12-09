using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;

namespace SimsModManager.Core.Data;

/// <summary>One embedded <c>NNNN_Name.sql</c> script.</summary>
internal sealed record Migration(int Version, string Name, string Sql);

/// <summary>
/// Applies the embedded <c>Data/Migrations/NNNN_Name.sql</c> scripts in order. Each script runs in its own
/// transaction together with its <c>schema_version</c> row, so a failed migration leaves the DB unchanged.
/// </summary>
/// <remarks>
/// Foreign keys are switched off while migrating. SQLite can't alter constraints in place; the standard fix is
/// "create new table, copy, DROP old, rename", and with foreign keys on, that DROP would cascade-delete every
/// child row (all tags, the whole undo history). Integrity is verified with <c>foreign_key_check</c> instead.
/// Commands and transactions use plain <c>using</c>: Microsoft.Data.Sqlite disposes synchronously anyway.
/// </remarks>
internal static class Migrations
{
    private const string ResourcePrefix = "Migrations/";

    public static IReadOnlyList<Migration> LoadEmbedded()
    {
        var assembly = typeof(Migrations).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .Select(n => Load(assembly, n))
            .OrderBy(m => m.Version)
            .ToList();
    }

    /// <summary>Brings the schema up to date. Returns the number of migrations applied.</summary>
    public static async Task<int> ApplyAsync(SqliteConnection connection, IReadOnlyList<Migration> migrations, CancellationToken ct)
    {
        await ExecuteAsync(connection, null, """
            CREATE TABLE IF NOT EXISTS schema_version (
                version     INTEGER PRIMARY KEY,
                name        TEXT    NOT NULL,
                applied_utc INTEGER NOT NULL
            ) STRICT;
            """, ct).ConfigureAwait(false);

        var current = await CurrentVersionAsync(connection, ct).ConfigureAwait(false);
        var latest = migrations.Count == 0 ? 0 : migrations[^1].Version;
        if (current > latest)
        {
            // Opening a DB written by a newer app version would risk silently mangling it; refuse instead.
            throw new InvalidOperationException(
                $"The index database is at schema version {current}, but this version of {ProductInfo.Name} only knows up to {latest}. Update the app.");
        }

        var pending = migrations.Where(m => m.Version > current).ToList();
        if (pending.Count == 0)
        {
            return 0;
        }

        // Must happen outside a transaction: inside one, SQLite silently ignores this pragma.
        await ExecuteAsync(connection, null, "PRAGMA foreign_keys = OFF;", ct).ConfigureAwait(false);
        try
        {
            foreach (var migration in pending)
            {
                using var transaction = connection.BeginTransaction();
                await ExecuteAsync(connection, transaction, migration.Sql, ct).ConfigureAwait(false); // runs every statement in the text
                await EnsureForeignKeysValidAsync(connection, transaction, migration, ct).ConfigureAwait(false);

                using (var record = connection.CreateCommand())
                {
                    record.Transaction = transaction;
                    record.CommandText = "INSERT INTO schema_version (version, name, applied_utc) VALUES ($version, $name, $applied)";
                    record.Parameters.AddWithValue("$version", migration.Version);
                    record.Parameters.AddWithValue("$name", migration.Name);
                    record.Parameters.AddWithValue("$applied", DateTime.UtcNow.Ticks);
                    await record.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                transaction.Commit();
            }
        }
        finally
        {
            // Pooled connections are reused: never hand one back with foreign keys off.
            await ExecuteAsync(connection, null, "PRAGMA foreign_keys = ON;", CancellationToken.None).ConfigureAwait(false);
        }

        return pending.Count;
    }

    public static async Task<int> CurrentVersionAsync(SqliteConnection connection, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version";
        var result = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private static async Task EnsureForeignKeysValidAsync(SqliteConnection connection, SqliteTransaction transaction, Migration migration, CancellationToken ct)
    {
        using var check = connection.CreateCommand();
        check.Transaction = transaction;
        check.CommandText = "PRAGMA foreign_key_check;";
        using var reader = await check.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            // Throwing before Commit rolls the whole migration back.
            throw new InvalidOperationException(
                $"Migration {migration.Version:D4}_{migration.Name} left a broken foreign key in table '{reader.GetString(0)}'.");
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static Migration Load(Assembly assembly, string resourceName)
    {
        var fileName = resourceName[ResourcePrefix.Length..^".sql".Length]; // "0001_Init"
        var separator = fileName.IndexOf('_', StringComparison.Ordinal);
        if (separator <= 0 || !int.TryParse(fileName.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            throw new InvalidOperationException($"Migration '{resourceName}' must be named NNNN_Name.sql.");
        }

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded migration '{resourceName}' not found.");
        using var reader = new StreamReader(stream);
        return new Migration(version, fileName[(separator + 1)..], reader.ReadToEnd());
    }
}
