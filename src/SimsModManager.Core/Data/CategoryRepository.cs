using System.Data;
using Dapper;
using SimsModManager.Core.Categories;

namespace SimsModManager.Core.Data;

/// <summary>
/// The <c>categories</c> table: the user's names (Feature C) and own folders (Feature F) for built-in categories, and
/// the user's own categories (Feature D); and <c>category_assignments</c>, the files the user put in another category.
/// Settings only: saving them changes no files, which move the next time the user organizes.
/// </summary>
public sealed class CategoryRepository(Database database)
{
    private sealed record Row(long Id, string? BuiltinKey, long? ParentId, string? Name, string? ShortName, string? Color, string? Folder);

    public Task<CategoryCatalog> GetAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rows = (await RowsAsync(connection, null, libraryId, ct).ConfigureAwait(false)).ToList();
            var keys = new Dictionary<long, CategoryKey>();
            foreach (var row in rows)
            {
                if (row.BuiltinKey is null)
                {
                    keys[row.Id] = CategoryKey.Custom(row.Id);
                }
                else if (CategoryKey.TryParse(row.BuiltinKey, out var key)) // a key from a newer version: ignored, not lost
                {
                    keys[row.Id] = key;
                }
            }

            return new CategoryCatalog(rows.Where(r => keys.ContainsKey(r.Id)).Select(r => new CategoryEntry(
                keys[r.Id], r.Name, r.ShortName, r.Folder,
                r.ParentId is { } parent && keys.TryGetValue(parent, out var parentKey) ? parentKey : null,
                r.Color)));
        }, ct);

    /// <summary>
    /// Makes <paramref name="catalog"/> the library's categories, in one transaction: built-in categories it doesn't set
    /// go back to their built-in names and the template's folders; the user's categories it no longer has are deleted
    /// (with their subcategories and assignments: those files go back to what was detected). Categories with a
    /// negative id are new and get a row. Returns the catalog as saved, with the new ids.
    /// </summary>
    public Task<CategoryCatalog> SaveAsync(long libraryId, CategoryCatalog catalog, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!catalog.IsValid)
        {
            throw new ArgumentException("The names or folders have problems; check them before saving.", nameof(catalog));
        }

        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var now = nowUtc.Ticks;
            await ExecuteAsync(connection, transaction,
                "UPDATE categories SET name = NULL, short_name = NULL, folder = NULL WHERE library_id = @libraryId AND builtin_key IS NOT NULL",
                new { libraryId }, ct).ConfigureAwait(false);
            foreach (var entry in catalog.Names.Where(e => !e.Key.IsCustom))
            {
                await ExecuteAsync(connection, transaction,
                    """
                    INSERT INTO categories (library_id, builtin_key, name, short_name, folder, created_utc)
                    VALUES (@libraryId, @key, @name, @shortName, @folder, @now)
                    ON CONFLICT (library_id, builtin_key) DO UPDATE
                      SET name = excluded.name, short_name = excluded.short_name, folder = excluded.folder
                    """,
                    new { libraryId, key = entry.Key.Code, name = entry.Name, shortName = entry.ShortName, folder = entry.Folder, now }, ct)
                    .ConfigureAwait(false);
            }

            // The user's own: delete the ones that are gone (cascades to their subcategories and assignments), then
            // write categories before subcategories so a new subcategory can point at a new category.
            var kept = catalog.Customs.Where(e => e.Key.CustomId > 0).Select(e => e.Key.CustomId).ToList();
            await ExecuteAsync(connection, transaction,
                "DELETE FROM categories WHERE library_id = @libraryId AND builtin_key IS NULL AND id NOT IN @kept",
                new { libraryId, kept }, ct).ConfigureAwait(false);
            var ids = new Dictionary<long, long>();
            var saved = new List<CategoryEntry>(catalog.Names.Where(e => !e.Key.IsCustom));
            foreach (var entry in catalog.Customs.OrderBy(e => catalog.IsSubcategory(e.Key)))
            {
                long? parentId = catalog.ParentOf(entry.Key) is { } parent
                    ? await RowIdAsync(connection, transaction, libraryId, parent, ids, now, ct).ConfigureAwait(false)
                    : null;
                var values = new { libraryId, parentId, name = entry.Name, shortName = entry.ShortName, color = entry.Color, folder = entry.Folder, now, id = entry.Key.CustomId };
                long id;
                if (entry.Key.CustomId > 0)
                {
                    await ExecuteAsync(connection, transaction,
                        """
                        UPDATE categories SET parent_id = @parentId, name = @name, short_name = @shortName, color = @color, folder = @folder
                        WHERE id = @id AND library_id = @libraryId AND builtin_key IS NULL
                        """,
                        values, ct).ConfigureAwait(false);
                    id = entry.Key.CustomId;
                }
                else
                {
                    id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                        """
                        INSERT INTO categories (library_id, builtin_key, parent_id, name, short_name, color, folder, created_utc)
                        VALUES (@libraryId, NULL, @parentId, @name, @shortName, @color, @folder, @now)
                        RETURNING id
                        """,
                        values, transaction, cancellationToken: ct)).ConfigureAwait(false);
                }

                ids[entry.Key.CustomId] = id;
                saved.Add(entry with
                {
                    Key = CategoryKey.Custom(id),
                    // As saved: a parent the catalog ignores (not a category) isn't written, so it isn't kept here either.
                    Parent = catalog.ParentOf(entry.Key) is { IsCustom: true } p && ids.TryGetValue(p.CustomId, out var newParent)
                        ? CategoryKey.Custom(newParent)
                        : catalog.ParentOf(entry.Key),
                });
            }

            await DeleteUnusedBuiltInRowsAsync(connection, transaction, libraryId, ct).ConfigureAwait(false);
            transaction.Commit();
            return new CategoryCatalog(saved);
        }, ct);
    }

    /// <summary>File id → the category the user put it in. Files without one aren't listed.</summary>
    public Task<IReadOnlyDictionary<long, CategoryKey>> AssignmentsAsync(long libraryId, CancellationToken ct = default) =>
        database.RunAsync<IReadOnlyDictionary<long, CategoryKey>>(async connection =>
        {
            var rows = await connection.QueryAsync<(long FileId, long CategoryId, string? BuiltinKey)>(new CommandDefinition(
                """
                SELECT a.file_id, c.id, c.builtin_key FROM category_assignments a
                JOIN categories c ON c.id = a.category_id
                WHERE c.library_id = @libraryId
                """,
                new { libraryId }, cancellationToken: ct)).ConfigureAwait(false);
            var assignments = new Dictionary<long, CategoryKey>();
            foreach (var row in rows)
            {
                if (row.BuiltinKey is null)
                {
                    assignments[row.FileId] = CategoryKey.Custom(row.CategoryId);
                }
                else if (CategoryKey.TryParse(row.BuiltinKey, out var key))
                {
                    assignments[row.FileId] = key;
                }
            }

            return assignments;
        }, ct);

    /// <summary>
    /// Puts <paramref name="fileIds"/> in <paramref name="category"/> (a built-in one or one of the user's), or, with
    /// null, back in what was detected. Changes no file. Returns how many files were assigned or reset.
    /// </summary>
    public Task<int> AssignAsync(long libraryId, IReadOnlyCollection<long> fileIds, CategoryKey? category, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fileIds);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var ids = fileIds.ToList();
            var count = 0;
            // In chunks: SQLite takes at most 32,766 parameters in one statement, and a selection can be the whole library.
            foreach (var chunk in ids.Chunk(500))
            {
                count += await ExecuteAsync(connection, transaction,
                    """
                    DELETE FROM category_assignments WHERE file_id IN @chunk
                      AND category_id IN (SELECT id FROM categories WHERE library_id = @libraryId)
                    """,
                    new { chunk, libraryId }, ct).ConfigureAwait(false);
            }
            if (category is { } key)
            {
                var categoryId = await RowIdAsync(connection, transaction, libraryId, key, [], nowUtc.Ticks, ct).ConfigureAwait(false)
                    ?? throw new ArgumentException($"The category {key} doesn't exist in this library.", nameof(category));
                count = 0;
                foreach (var id in ids)
                {
                    count += await ExecuteAsync(connection, transaction,
                        """
                        INSERT INTO category_assignments (file_id, category_id, created_utc)
                        SELECT @id, @categoryId, @now WHERE EXISTS (SELECT 1 FROM files f JOIN categories c ON c.id = @categoryId
                                                                     WHERE f.id = @id AND c.library_id = @libraryId)
                        """,
                        new { id, categoryId, now = nowUtc.Ticks, libraryId }, ct).ConfigureAwait(false);
                }
            }

            await DeleteUnusedBuiltInRowsAsync(connection, transaction, libraryId, ct).ConfigureAwait(false);
            transaction.Commit();
            return count;
        }, ct);
    }

    // The row of a category: one of the user's (by id, or a new one written earlier in this save), or a built-in one,
    // whose row is made when it has none yet (a subcategory or a file needs something to point at).
    private static async Task<long?> RowIdAsync(
        IDbConnection connection, IDbTransaction transaction, long libraryId, CategoryKey key, Dictionary<long, long> newIds, long now, CancellationToken ct)
    {
        if (key.IsCustom)
        {
            if (newIds.TryGetValue(key.CustomId, out var saved))
            {
                return saved;
            }

            return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                "SELECT id FROM categories WHERE id = @id AND library_id = @libraryId AND builtin_key IS NULL",
                new { id = key.CustomId, libraryId }, transaction, cancellationToken: ct)).ConfigureAwait(false);
        }

        await ExecuteAsync(connection, transaction,
            """
            INSERT INTO categories (library_id, builtin_key, created_utc) VALUES (@libraryId, @key, @now)
            ON CONFLICT (library_id, builtin_key) DO NOTHING
            """,
            new { libraryId, key = key.Code, now }, ct).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT id FROM categories WHERE library_id = @libraryId AND builtin_key = @key",
            new { libraryId, key = key.Code }, transaction, cancellationToken: ct)).ConfigureAwait(false);
    }

    // A built-in row with nothing left to say, and that no subcategory of the user's or assigned file points at.
    private static Task<int> DeleteUnusedBuiltInRowsAsync(IDbConnection connection, IDbTransaction transaction, long libraryId, CancellationToken ct) =>
        ExecuteAsync(connection, transaction,
            """
            DELETE FROM categories WHERE library_id = @libraryId AND builtin_key IS NOT NULL
              AND name IS NULL AND short_name IS NULL AND folder IS NULL
              AND id NOT IN (SELECT parent_id FROM categories WHERE parent_id IS NOT NULL)
              AND id NOT IN (SELECT category_id FROM category_assignments)
            """,
            new { libraryId }, ct);

    private static Task<IEnumerable<Row>> RowsAsync(IDbConnection connection, IDbTransaction? transaction, long libraryId, CancellationToken ct) =>
        connection.QueryAsync<Row>(new CommandDefinition(
            """
            SELECT id AS Id, builtin_key AS BuiltinKey, parent_id AS ParentId, name AS Name, short_name AS ShortName,
                   color AS Color, folder AS Folder
            FROM categories WHERE library_id = @libraryId
            """,
            new { libraryId }, transaction, cancellationToken: ct));

    private static Task<int> ExecuteAsync(IDbConnection connection, IDbTransaction transaction, string sql, object args, CancellationToken ct) =>
        connection.ExecuteAsync(new CommandDefinition(sql, args, transaction, cancellationToken: ct));
}
