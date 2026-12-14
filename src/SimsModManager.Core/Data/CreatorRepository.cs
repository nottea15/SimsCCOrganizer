using Dapper;
using Microsoft.Data.Sqlite;
using SimsModManager.Core.Creators;

namespace SimsModManager.Core.Data;

/// <summary>
/// The <c>creators</c> and <c>creator_rules</c> tables: what the user taught the detector in the creator review.
/// A <c>creators</c> row is a creator the user confirmed (by Confirm, Rename, Merge into or a rule's target). The
/// detections themselves are never stored: <see cref="CreatorDetector"/> recomputes them from these on every load.
/// Creators are shared by all libraries: the same creator makes CC for every Sims 4 folder.
/// </summary>
public sealed class CreatorRepository(Database database)
{
    /// <summary>Everything the detector needs: rules (aliases included), highest priority then newest first, and confirmed names.</summary>
    public Task<CreatorRuleSet> GetRuleSetAsync(CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            var rules = await connection.QueryAsync<RuleRow>(new CommandDefinition(
                """
                SELECT r.kind AS Kind, r.pattern AS Pattern, c.name AS Creator, r.priority AS Priority
                FROM creator_rules r JOIN creators c ON c.id = r.creator_id
                ORDER BY r.priority DESC, r.id DESC
                """, cancellationToken: ct)).ConfigureAwait(false);
            var names = await connection.QueryAsync<string>(new CommandDefinition(
                "SELECT name FROM creators ORDER BY id", cancellationToken: ct)).ConfigureAwait(false);
            var ignored = await connection.QueryAsync<string>(new CommandDefinition(
                "SELECT name FROM ignored_creator_names ORDER BY id", cancellationToken: ct)).ConfigureAwait(false);
            var unknown = await connection.QueryAsync<string>(new CommandDefinition(
                "SELECT file_name FROM unattributed_files ORDER BY id", cancellationToken: ct)).ConfigureAwait(false);

            var parsed = rules
                .Select(r => Enum.TryParse<CreatorRuleKind>(r.Kind, out var kind) ? new CreatorRule(kind, r.Pattern, r.Creator, (int)r.Priority) : null)
                .OfType<CreatorRule>() // a kind from a newer app version is skipped, not misread
                .ToList();
            return new CreatorRuleSet(parsed, [.. names]) { NotCreators = [.. ignored], UnknownFiles = [.. unknown] };
        }, ct);

    /// <summary>
    /// "Not a creator": the detector stops using the name. Only for a name the user hasn't confirmed (the review
    /// offers it only then); a confirmed creator or one with rules is left alone and the result is false.
    /// </summary>
    public Task<bool> IgnoreAsync(string name, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return database.RunAsync(async connection => await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ignored_creator_names (name, name_key, created_utc)
            SELECT @name, @key, @now WHERE NOT EXISTS (SELECT 1 FROM creators WHERE name_key = @key)
            ON CONFLICT (name_key) DO NOTHING
            """,
            new { name = name.Trim(), key = CreatorNames.KeyOf(name), now = nowUtc.Ticks }, cancellationToken: ct)).ConfigureAwait(false) > 0, ct);
    }

    /// <summary>Takes a name off the "Not a creator" list (the review's Undo and the ↺ chips).</summary>
    public Task RestoreAsync(string name, CancellationToken ct = default) =>
        database.RunAsync(connection => connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM ignored_creator_names WHERE name_key = @key",
            new { key = CreatorNames.KeyOf(name) }, cancellationToken: ct)), ct);

    /// <summary>
    /// "Move to…": these file names belong to <paramref name="creator"/> (confirmed, created if new). A file name
    /// already moved before is moved again, not doubled. Returns everything it changed, which is what
    /// <see cref="RestoreFilesAsync"/> needs to undo it exactly.
    /// </summary>
    public Task<FileAssignment> AssignFilesAsync(
        IReadOnlyCollection<string> fileNames, string creator, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creator);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var key = CreatorNames.KeyOf(creator);
            var existed = await ExistsAsync(connection, transaction, "creators", key, ct).ConfigureAwait(false);
            var wasIgnored = await ExistsAsync(connection, transaction, "ignored_creator_names", key, ct).ConfigureAwait(false);
            var id = await GetOrCreateAsync(connection, transaction, creator, rename: false, nowUtc, ct).ConfigureAwait(false);
            var wasUnknown = await RemoveUnattributedAsync(connection, transaction, fileNames, ct).ConfigureAwait(false);
            var previous = await AssignAsync(connection, transaction, fileNames, id, nowUtc, ct).ConfigureAwait(false);
            transaction.Commit();
            return new FileAssignment(creator.Trim(), previous, CreatedCreator: !existed, WasIgnored: wasIgnored) { WasUnknown = wasUnknown };
        }, ct);
    }

    /// <summary>
    /// "Move to Unknown": these file names get no creator at all, whatever their name, folder or zip says. Their
    /// "Move to…" rules go. Returns what it changed, for <see cref="RestoreFilesAsync"/>.
    /// </summary>
    public Task<FileAssignment> MoveToUnknownAsync(IReadOnlyCollection<string> fileNames, DateTime nowUtc, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var wasUnknown = await RemoveUnattributedAsync(connection, transaction, fileNames, ct).ConfigureAwait(false);
            var previous = await RemoveFileRulesAsync(connection, transaction, fileNames, ct).ConfigureAwait(false);
            await InsertUnattributedAsync(connection, transaction, [.. previous.Keys], nowUtc, ct).ConfigureAwait(false);
            transaction.Commit();
            return new FileAssignment("", previous, CreatedCreator: false, WasIgnored: false) { WasUnknown = wasUnknown };
        }, ct);

    /// <summary>"Reset": the detector decides about these file names again.</summary>
    public Task ResetFilesAsync(IReadOnlyCollection<string> fileNames, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            await RemoveUnattributedAsync(connection, transaction, fileNames, ct).ConfigureAwait(false);
            await RemoveFileRulesAsync(connection, transaction, fileNames, ct).ConfigureAwait(false);
            transaction.Commit();
            return 0;
        }, ct);

    /// <summary>
    /// Undoes <see cref="AssignFilesAsync"/> in one transaction: each file name goes back to its earlier creator, or
    /// to the detector; a creator the move created goes away again (unless something else points at it since), and
    /// a name the move took off the "Not a creator" list goes back on it.
    /// </summary>
    public Task RestoreFilesAsync(FileAssignment assignment, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            await RestoreAsync(connection, transaction, assignment, nowUtc, ct).ConfigureAwait(false);
            await InsertUnattributedAsync(connection, transaction, assignment.WasUnknown, nowUtc, ct).ConfigureAwait(false);
            var key = assignment.Creator.Length == 0 ? "" : CreatorNames.KeyOf(assignment.Creator);
            if (assignment.CreatedCreator)
            {
                await DeleteIfUnusedAsync(connection, transaction, key, ct).ConfigureAwait(false);
            }

            if (assignment.WasIgnored)
            {
                await IgnoreAgainAsync(connection, transaction, assignment.Creator, nowUtc, ct).ConfigureAwait(false);
            }

            transaction.Commit();
            return 0;
        }, ct);
    }

    /// <summary>Marks creators as confirmed (the review's Confirm and "Confirm all ≥ 85%"). Already confirmed ones stay as they are.</summary>
    public Task ConfirmAsync(IReadOnlyCollection<string> names, DateTime nowUtc, CancellationToken ct = default) =>
        database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (var name in names)
            {
                await GetOrCreateAsync(connection, transaction, name, rename: false, nowUtc, ct).ConfigureAwait(false);
            }

            transaction.Commit();
            return 0;
        }, ct);

    /// <summary>
    /// Takes back a confirmation. A creator that rules point to stays (removing it would delete the rules); the
    /// result says whether it was removed.
    /// </summary>
    public async Task<bool> UnconfirmAsync(string name, CancellationToken ct = default) =>
        await UnconfirmAsync([name], ct).ConfigureAwait(false) > 0;

    /// <summary>
    /// Takes back several confirmations in one transaction (the Undo of "Confirm 3"); creators with rules stay.
    /// Returns how many were removed.
    /// </summary>
    public Task<int> UnconfirmAsync(IReadOnlyCollection<string> names, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var removed = 0;
            foreach (var name in names)
            {
                removed += await connection.ExecuteAsync(new CommandDefinition(
                    """
                    DELETE FROM creators
                    WHERE name_key = @key AND NOT EXISTS (SELECT 1 FROM creator_rules r WHERE r.creator_id = creators.id)
                    """,
                    new { key = CreatorNames.KeyOf(name) }, transaction, cancellationToken: ct)).ConfigureAwait(false);
            }

            transaction.Commit();
            return removed;
        }, ct);
    }

    /// <summary>
    /// "<paramref name="from"/> is really <paramref name="into"/>": Rename and Merge into are the same thing. The
    /// target is confirmed (with this spelling); a different name gets an alias, and a confirmed creator under the
    /// old name hands its rules over and goes away. Renaming to an existing creator's name merges the two.
    /// </summary>
    public Task MergeAsync(string from, string into, DateTime nowUtc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(into))
        {
            throw new ArgumentException("Both names are needed.");
        }

        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var target = await GetOrCreateAsync(connection, transaction, into, rename: true, nowUtc, ct).ConfigureAwait(false);
            var fromKey = CreatorNames.KeyOf(from);
            if (fromKey != CreatorNames.KeyOf(into))
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE creator_rules SET creator_id = @target
                    WHERE creator_id = (SELECT id FROM creators WHERE name_key = @fromKey);
                    DELETE FROM creators WHERE name_key = @fromKey;
                    """,
                    new { target, fromKey }, transaction, cancellationToken: ct)).ConfigureAwait(false);

                // An older alias of the same name is replaced. Keys are compared here, not with SQLite's upper(),
                // which only folds A-Z (CreatorNames.KeyOf folds all of Unicode).
                var aliases = await connection.QueryAsync<(long Id, string Pattern)>(new CommandDefinition(
                    "SELECT id, pattern FROM creator_rules WHERE kind = 'Alias'", transaction: transaction, cancellationToken: ct)).ConfigureAwait(false);
                foreach (var (id, _) in aliases.Where(a => CreatorNames.KeyOf(a.Pattern) == fromKey))
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        "DELETE FROM creator_rules WHERE id = @id", new { id }, transaction, cancellationToken: ct)).ConfigureAwait(false);
                }

                await InsertRuleAsync(connection, transaction, CreatorRuleKind.Alias, from.Trim(), target, nowUtc, ct).ConfigureAwait(false);
            }

            transaction.Commit();
            return 0;
        }, ct);
    }

    /// <summary>A user rule ("file names starting with xyz_ are by xyzStudio"). The creator is confirmed too.</summary>
    public Task AddRuleAsync(CreatorRuleKind kind, string pattern, string creator, DateTime nowUtc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrWhiteSpace(creator))
        {
            throw new ArgumentException("A rule needs a pattern and a creator.");
        }

        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var id = await GetOrCreateAsync(connection, transaction, creator, rename: false, nowUtc, ct).ConfigureAwait(false);
            await InsertRuleAsync(connection, transaction, kind, pattern, id, nowUtc, ct).ConfigureAwait(false);
            transaction.Commit();
            return 0;
        }, ct);
    }

    /// <summary>
    /// Moves groups of unknown files to creators in one transaction: a group with a rule gets the rule (unless the same
    /// rule is already there) and its files come off the "Move to Unknown" list, so the rule can claim them; a group
    /// without one is assigned file by file. Every target creator is confirmed. Returns what changed, for
    /// <see cref="UndoGroupsAsync"/>.
    /// </summary>
    public Task<GroupMoveResult> MoveGroupsAsync(IReadOnlyList<GroupMove> moves, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(moves);
        if (moves.Any(m => string.IsNullOrWhiteSpace(m.Creator) || (m.RuleKind is not null && string.IsNullOrWhiteSpace(m.RulePattern))))
        {
            throw new ArgumentException("Each group needs a creator, and a rule needs a pattern.", nameof(moves));
        }

        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            var ruleIds = new List<long>();
            var assignments = new List<FileAssignment>();
            var newCreators = new List<string>();
            var wereIgnored = new List<string>();
            var wasUnknown = new List<string>();
            foreach (var move in moves)
            {
                var name = move.Creator.Trim();
                var key = CreatorNames.KeyOf(name);
                if (!await ExistsAsync(connection, transaction, "creators", key, ct).ConfigureAwait(false))
                {
                    newCreators.Add(name);
                }

                if (await ExistsAsync(connection, transaction, "ignored_creator_names", key, ct).ConfigureAwait(false))
                {
                    wereIgnored.Add(name);
                }

                var id = await GetOrCreateAsync(connection, transaction, name, rename: false, nowUtc, ct).ConfigureAwait(false);
                var unknown = await RemoveUnattributedAsync(connection, transaction, move.FileNames, ct).ConfigureAwait(false);
                wasUnknown.AddRange(unknown);
                if (move is { RuleKind: { } kind, RulePattern: { } pattern })
                {
                    var same = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                        "SELECT id FROM creator_rules WHERE creator_id = @id AND kind = @kind AND pattern = @pattern",
                        new { id, kind = kind.ToString(), pattern }, transaction, cancellationToken: ct)).ConfigureAwait(false);
                    if (same is null)
                    {
                        await InsertRuleAsync(connection, transaction, kind, pattern, id, nowUtc, ct).ConfigureAwait(false);
                        ruleIds.Add(await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                            "SELECT last_insert_rowid()", transaction: transaction, cancellationToken: ct)).ConfigureAwait(false));
                    }
                }
                else
                {
                    var previous = await AssignAsync(connection, transaction, move.FileNames, id, nowUtc, ct).ConfigureAwait(false);
                    assignments.Add(new FileAssignment(name, previous, CreatedCreator: false, WasIgnored: false));
                }
            }

            transaction.Commit();
            return new GroupMoveResult(ruleIds, assignments, [.. newCreators.Distinct(StringComparer.OrdinalIgnoreCase)],
                [.. wereIgnored.Distinct(StringComparer.OrdinalIgnoreCase)], wasUnknown);
        }, ct);
    }

    /// <summary>
    /// Undoes <see cref="MoveGroupsAsync"/> in one transaction: its rules go, each assigned file goes back to its earlier
    /// creator (or the detector), names it took off the "Move to Unknown" and "Not a creator" lists go back on them, and
    /// creators it confirmed are unconfirmed again unless a rule points at them by now.
    /// </summary>
    public Task UndoGroupsAsync(GroupMoveResult result, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        return database.RunAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (var id in result.AddedRuleIds)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM creator_rules WHERE id = @id", new { id }, transaction, cancellationToken: ct)).ConfigureAwait(false);
            }

            // Last move first: a file name in two groups recorded the first group's creator as its "previous", so
            // undoing in order would leave it there.
            foreach (var assignment in result.Assignments.Reverse())
            {
                await RestoreAsync(connection, transaction, assignment, nowUtc, ct).ConfigureAwait(false);
            }

            await InsertUnattributedAsync(connection, transaction, result.WasUnknown, nowUtc, ct).ConfigureAwait(false);
            foreach (var name in result.NewCreators)
            {
                await DeleteIfUnusedAsync(connection, transaction, CreatorNames.KeyOf(name), ct).ConfigureAwait(false);
            }

            foreach (var name in result.WereIgnored)
            {
                await IgnoreAgainAsync(connection, transaction, name, nowUtc, ct).ConfigureAwait(false);
            }

            transaction.Commit();
            return 0;
        }, ct);
    }

    /// <summary>Puts each file name of <paramref name="assignment"/> back with its earlier creator, or with the detector.</summary>
    private static async Task RestoreAsync(
        SqliteConnection connection, SqliteTransaction transaction, FileAssignment assignment, DateTime nowUtc, CancellationToken ct)
    {
        await RemoveFileRulesAsync(connection, transaction, [.. assignment.Previous.Keys], ct).ConfigureAwait(false);
        await RemoveUnattributedAsync(connection, transaction, [.. assignment.Previous.Keys], ct).ConfigureAwait(false);
        foreach (var group in assignment.Previous.GroupBy(p => p.Value, StringComparer.Ordinal))
        {
            if (group.Key is { } earlier)
            {
                var id = await GetOrCreateAsync(connection, transaction, earlier, rename: false, nowUtc, ct).ConfigureAwait(false);
                await AssignAsync(connection, transaction, [.. group.Select(p => p.Key)], id, nowUtc, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Unconfirms a creator again, unless a rule (or a moved file) points at it.</summary>
    private static Task<int> DeleteIfUnusedAsync(SqliteConnection connection, SqliteTransaction transaction, string key, CancellationToken ct) =>
        connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM creators
            WHERE name_key = @key AND NOT EXISTS (SELECT 1 FROM creator_rules r WHERE r.creator_id = creators.id)
            """, new { key }, transaction, cancellationToken: ct));

    /// <summary>Puts a name back on the "Not a creator" list, unless it is a confirmed creator by now.</summary>
    private static Task<int> IgnoreAgainAsync(
        SqliteConnection connection, SqliteTransaction transaction, string name, DateTime nowUtc, CancellationToken ct) =>
        connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ignored_creator_names (name, name_key, created_utc)
            SELECT @name, @key, @now WHERE NOT EXISTS (SELECT 1 FROM creators WHERE name_key = @key)
            ON CONFLICT (name_key) DO NOTHING
            """, new { name, key = CreatorNames.KeyOf(name), now = nowUtc.Ticks }, transaction, cancellationToken: ct));

    private static async Task<long> GetOrCreateAsync(
        SqliteConnection connection, SqliteTransaction transaction, string name, bool rename, DateTime nowUtc, CancellationToken ct)
    {
        var display = name.Trim();
        var conflict = rename ? "DO UPDATE SET name = excluded.name" : "DO NOTHING";
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO creators (name, name_key, created_utc) VALUES (@display, @key, @now) ON CONFLICT (name_key) {conflict}",
            new { display, key = CreatorNames.KeyOf(display), now = nowUtc.Ticks }, transaction, cancellationToken: ct)).ConfigureAwait(false);

        // Confirming a name, or pointing a rule at it, means it is a creator after all.
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM ignored_creator_names WHERE name_key = @key",
            new { key = CreatorNames.KeyOf(display) }, transaction, cancellationToken: ct)).ConfigureAwait(false);

        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT id FROM creators WHERE name_key = @key",
            new { key = CreatorNames.KeyOf(display) }, transaction, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the FileName rules for these names (ignoring case) and returns each distinct name, as first given,
    /// with the creator it pointed to (null: none).
    /// </summary>
    private static async Task<Dictionary<string, string?>> RemoveFileRulesAsync(
        SqliteConnection connection, SqliteTransaction transaction, IReadOnlyCollection<string> fileNames, CancellationToken ct)
    {
        var previous = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in fileNames.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            previous.TryAdd(name.Trim(), null);
        }

        if (previous.Count == 0)
        {
            return previous;
        }

        // Compared here, not in SQL: SQLite's NOCASE folds only A-Z.
        var existing = await connection.QueryAsync<(long Id, string Pattern, string Creator)>(new CommandDefinition(
            """
            SELECT r.id, r.pattern, c.name FROM creator_rules r JOIN creators c ON c.id = r.creator_id
            WHERE r.kind = 'FileName' ORDER BY r.id DESC
            """, transaction: transaction, cancellationToken: ct)).ConfigureAwait(false);
        foreach (var (id, pattern, creator) in existing.Where(r => previous.ContainsKey(r.Pattern.Trim())))
        {
            previous[pattern.Trim()] ??= creator; // newest first: the one in force
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM creator_rules WHERE id = @id", new { id }, transaction, cancellationToken: ct)).ConfigureAwait(false);
        }

        return previous;
    }

    /// <summary>Replaces the FileName rules for these names with ones pointing at <paramref name="creatorId"/>; returns the earlier creators.</summary>
    private static async Task<Dictionary<string, string?>> AssignAsync(SqliteConnection connection, SqliteTransaction transaction,
        IReadOnlyCollection<string> fileNames, long creatorId, DateTime nowUtc, CancellationToken ct)
    {
        var previous = await RemoveFileRulesAsync(connection, transaction, fileNames, ct).ConfigureAwait(false);
        foreach (var fileName in previous.Keys)
        {
            await InsertRuleAsync(connection, transaction, CreatorRuleKind.FileName, fileName, creatorId, nowUtc, ct).ConfigureAwait(false);
        }

        return previous;
    }

    /// <summary>Takes these file names off the "Move to Unknown" list; returns the ones that were on it, as stored.</summary>
    private static async Task<List<string>> RemoveUnattributedAsync(
        SqliteConnection connection, SqliteTransaction transaction, IReadOnlyCollection<string> fileNames, CancellationToken ct)
    {
        var removed = new List<string>();
        foreach (var key in fileNames.Where(n => !string.IsNullOrWhiteSpace(n)).Select(FileKeyOf).Distinct(StringComparer.Ordinal))
        {
            var name = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
                "DELETE FROM unattributed_files WHERE file_key = @key RETURNING file_name",
                new { key }, transaction, cancellationToken: ct)).ConfigureAwait(false);
            if (name is not null)
            {
                removed.Add(name);
            }
        }

        return removed;
    }

    private static async Task InsertUnattributedAsync(
        SqliteConnection connection, SqliteTransaction transaction, IReadOnlyCollection<string> fileNames, DateTime nowUtc, CancellationToken ct)
    {
        foreach (var fileName in fileNames.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO unattributed_files (file_name, file_key, created_utc) VALUES (@fileName, @key, @now)
                ON CONFLICT (file_key) DO NOTHING
                """,
                new { fileName = fileName.Trim(), key = FileKeyOf(fileName), now = nowUtc.Ticks }, transaction, cancellationToken: ct)).ConfigureAwait(false);
        }
    }

    /// <summary>One key per file name, ignoring case beyond A-Z (which is all SQLite's NOCASE folds).</summary>
    private static string FileKeyOf(string fileName) => fileName.Trim().ToUpperInvariant();

    /// <summary><paramref name="table"/> is one of ours, never user input.</summary>
    private static Task<bool> ExistsAsync(SqliteConnection connection, SqliteTransaction transaction, string table, string key, CancellationToken ct) =>
        connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            $"SELECT EXISTS (SELECT 1 FROM {table} WHERE name_key = @key)", new { key }, transaction, cancellationToken: ct));

    private static Task<int> InsertRuleAsync(SqliteConnection connection, SqliteTransaction transaction,
        CreatorRuleKind kind, string pattern, long creatorId, DateTime nowUtc, CancellationToken ct) =>
        connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO creator_rules (creator_id, kind, pattern, created_utc) VALUES (@creatorId, @kind, @pattern, @now)",
            new { creatorId, kind = kind.ToString(), pattern, now = nowUtc.Ticks }, transaction, cancellationToken: ct));

    private sealed record RuleRow(string Kind, string Pattern, string Creator, long Priority);
}
