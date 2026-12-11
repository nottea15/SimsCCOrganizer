using Dapper;
using SimsModManager.Core.Categories;

namespace SimsModManager.Core.Data;

/// <summary>
/// The <c>categories</c> table: the user's names for built-in categories (Feature C). Settings only: saving them
/// changes no files, which move the next time the user organizes.
/// </summary>
public sealed class CategoryRepository(Database database)
{
    public Task<CategoryCatalog> GetAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = await connection.QueryAsync<(string Key, string? Name, string? ShortName)>(new CommandDefinition(
                "SELECT builtin_key, name, short_name FROM categories WHERE library_id = @libraryId AND builtin_key IS NOT NULL",
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);
            var names = new List<CategoryName>();
            foreach (var row in rows)
            {
                if (CategoryKey.TryParse(row.Key, out var key)) // a key from a newer version: ignored, not lost
                {
                    names.Add(new CategoryName(key, row.Name, row.ShortName));
                }
            }

            return new CategoryCatalog(names);
        }, ct);

    /// <summary>
    /// Makes <paramref name="catalog"/>'s names the library's names, in one transaction: categories it doesn't rename
    /// go back to their built-in names. Other settings on the same rows (a category's own folder) are kept.
    /// </summary>
    public Task SaveNamesAsync(long libraryId, CategoryCatalog catalog, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!catalog.IsValid)
        {
            throw new ArgumentException("The names have problems; check them before saving.", nameof(catalog));
        }

        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE categories SET name = NULL, short_name = NULL WHERE library_id = @libraryId AND builtin_key IS NOT NULL",
                new { libraryId }, transaction, cancellationToken: ct)).ConfigureAwait(false);
            foreach (var name in catalog.Names)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO categories (library_id, builtin_key, name, short_name, created_utc)
                    VALUES (@libraryId, @key, @name, @shortName, @now)
                    ON CONFLICT (library_id, builtin_key) DO UPDATE SET name = excluded.name, short_name = excluded.short_name
                    """,
                    new { libraryId, key = name.Key.Code, name = name.Name, shortName = name.ShortName, now = nowUtc.Ticks },
                    transaction, cancellationToken: ct)).ConfigureAwait(false);
            }

            await connection.ExecuteAsync(new CommandDefinition(
                """
                DELETE FROM categories WHERE library_id = @libraryId AND builtin_key IS NOT NULL
                  AND name IS NULL AND short_name IS NULL AND folder IS NULL
                """,
                new { libraryId }, transaction, cancellationToken: ct)).ConfigureAwait(false);
            transaction.Commit();
            return catalog.Names.Count;
        }, ct);
    }
}
