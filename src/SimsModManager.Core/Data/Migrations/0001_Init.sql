-- 0001_Init: the initial schema. Never edit this file once it has shipped: add 0002_*.sql instead (CLAUDE.md rule 29).
-- STRICT tables make SQLite enforce column types (by default it stores anything anywhere).
-- Conventions:
--   * Times are .NET ticks in UTC (INTEGER). Enums are stored by name (TEXT); [Flags] enums as their integer value.
--     Allowed enum values are validated in C#, not with CHECK lists: changing a CHECK later means rebuilding the table.
--   * Case-insensitive identity (paths, names, tags) uses a separate *_key column filled in C# with
--     ToUpperInvariant(). SQLite's NOCASE only folds A-Z, while Windows paths are case-insensitive for all of
--     Unicode (e.g. Cyrillic folder names). The original column keeps the display casing.
--   * Migration runner: foreign keys are switched off while a migration runs (so a table rebuild doesn't fire
--     ON DELETE CASCADE) and checked with PRAGMA foreign_key_check before commit.

-- One row per Sims 4 user folder ("The Sims 4") the app has indexed.
CREATE TABLE libraries (
    id                INTEGER PRIMARY KEY,
    root_path         TEXT    NOT NULL,
    root_key          TEXT    NOT NULL UNIQUE,
    max_package_depth INTEGER NOT NULL,  -- Resource.cfg depth the stored problems were computed with (-1 = unknown)
    index_version     INTEGER NOT NULL,  -- LibraryIndexer.IndexVersion of the last scan; a mismatch forces a full re-inspection
    last_scan_utc     INTEGER
) STRICT;

CREATE TABLE creators (
    id          INTEGER PRIMARY KEY,
    name        TEXT    NOT NULL,
    name_key    TEXT    NOT NULL UNIQUE,
    created_utc INTEGER NOT NULL
) STRICT;

-- User rules: "files matching X belong to creator Y". Highest priority wins.
CREATE TABLE creator_rules (
    id          INTEGER PRIMARY KEY,
    creator_id  INTEGER NOT NULL REFERENCES creators (id) ON DELETE CASCADE,
    kind        TEXT    NOT NULL,  -- CreatorRuleKind: Prefix, Regex, Domain, Folder, …
    pattern     TEXT    NOT NULL,
    priority    INTEGER NOT NULL DEFAULT 0,
    created_utc INTEGER NOT NULL
) STRICT;

-- One row per file under Mods. Rows are soft-removed (removed_utc) when a file disappears, so tags,
-- creator assignments and history survive a file being temporarily moved out.
CREATE TABLE files (
    id              INTEGER PRIMARY KEY,
    library_id      INTEGER NOT NULL REFERENCES libraries (id) ON DELETE CASCADE,
    relative_path   TEXT    NOT NULL,  -- relative to Mods, as last seen on disk (display casing)
    path_key        TEXT    NOT NULL,  -- relative_path.ToUpperInvariant(): the identity used for lookups
    size_bytes      INTEGER NOT NULL,
    last_write_utc  INTEGER NOT NULL,
    kind            TEXT    NOT NULL,
    depth           INTEGER NOT NULL,
    content_hash    TEXT,
    category        TEXT    NOT NULL,
    cas_subcategory TEXT,
    hints           INTEGER NOT NULL DEFAULT 0,
    problems        INTEGER NOT NULL DEFAULT 0,
    error           TEXT,
    resource_count  INTEGER,
    script_modules  TEXT,              -- top-level Python modules, comma-separated
    creator_id      INTEGER REFERENCES creators (id) ON DELETE SET NULL,
    first_seen_utc  INTEGER NOT NULL,
    last_seen_utc   INTEGER NOT NULL,
    removed_utc     INTEGER,
    UNIQUE (library_id, path_key)
) STRICT;

CREATE INDEX ix_files_category ON files (library_id, category, cas_subcategory);
CREATE INDEX ix_files_hash ON files (content_hash, size_bytes) WHERE content_hash IS NOT NULL;
CREATE INDEX ix_files_creator ON files (creator_id);
CREATE INDEX ix_files_last_seen ON files (library_id, last_seen_utc);

-- The resource index of every package (TGI = type, group, instance), for conflict detection.
-- Instance is an unsigned 64-bit id stored in SQLite's signed INTEGER (same bits; C# casts with unchecked).
CREATE TABLE resources (
    file_id  INTEGER NOT NULL REFERENCES files (id) ON DELETE CASCADE,
    type     INTEGER NOT NULL,
    grp      INTEGER NOT NULL,
    instance INTEGER NOT NULL,
    PRIMARY KEY (file_id, type, grp, instance)
) STRICT, WITHOUT ROWID;

CREATE INDEX ix_resources_tgi ON resources (type, grp, instance);

-- The user's own labels ("favorite", "for Sim X").
CREATE TABLE tags (
    file_id INTEGER NOT NULL REFERENCES files (id) ON DELETE CASCADE,
    tag     TEXT    NOT NULL,  -- display text
    tag_key TEXT    NOT NULL,  -- tag.ToUpperInvariant()
    PRIMARY KEY (file_id, tag_key)
) STRICT, WITHOUT ROWID;

CREATE INDEX ix_tags_key ON tags (tag_key);

-- Operation journal (see .claude/skills/safe-file-operations and docs/TECHNICAL.md §3.6).
-- A batch is persisted with all its steps before anything on disk changes; each step's status is updated
-- right after it succeeds, so crash recovery knows exactly how far it got.
CREATE TABLE operations (
    id           INTEGER PRIMARY KEY,
    library_id   INTEGER NOT NULL REFERENCES libraries (id) ON DELETE CASCADE,
    kind         TEXT    NOT NULL,  -- OperationKind: Organize, Disable, Enable, Trash, Merge, Unmerge, Undo, …
    description  TEXT    NOT NULL,
    status       TEXT    NOT NULL,  -- OperationStatus: Planned, Running, RollingBack, Done, Failed, RolledBack, …
    undo_of      INTEGER REFERENCES operations (id),
    created_utc  INTEGER NOT NULL,
    started_utc  INTEGER,
    finished_utc INTEGER
) STRICT;

CREATE INDEX ix_operations_status ON operations (status);

-- Path convention: source_path/target_path are relative to the Sims 4 root, except for locations the app owns,
-- which are absolute (the app trash under %LocalAppData%\SimsModManager\trash\<operation id>\, temp files for
-- merge output). target_path is final when the step is persisted: collision suffixes (" (2)") are resolved
-- during planning, never at execution time, so recovery can trust "target exists and source doesn't".
CREATE TABLE operation_steps (
    id           INTEGER PRIMARY KEY,
    operation_id INTEGER NOT NULL REFERENCES operations (id) ON DELETE CASCADE,
    seq          INTEGER NOT NULL,
    action       TEXT    NOT NULL,  -- StepAction: Move, CreateDirectory, Trash, WriteNewFile, DeleteDirectoryIfEmpty, …
    source_path  TEXT,
    target_path  TEXT,
    status       TEXT    NOT NULL,  -- StepStatus: Planned, Done, Skipped, Failed, RolledBack, …
    error        TEXT,
    done_utc     INTEGER,
    UNIQUE (operation_id, seq)
) STRICT;
