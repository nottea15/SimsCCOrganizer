-- 0002_DisabledFiles: the index also tracks disabled files (Phase 6).
-- Disabling a file moves it from Mods\<path> to Mods_Disabled\<path> (the same relative path, mirrored), so
-- the game no longer loads it. Its row keeps its id (tags, creator, "date added" survive) and gets disabled = 1.
-- relative_path stays relative to whichever of the two folders the file is in.
--
-- The identity becomes (library, disabled, path): Mods\a.package and Mods_Disabled\a.package can both exist
-- (a user disables a mod, then downloads a newer version under the same name). SQLite can't change a UNIQUE
-- constraint in place, so this is the documented table rebuild: create the new table, copy, drop, rename.
-- The migration runner switches foreign keys off around it, so the DROP doesn't cascade into resources/tags,
-- and the rename makes their REFERENCES files (id) point at the new table.

CREATE TABLE files_new (
    id              INTEGER PRIMARY KEY,
    library_id      INTEGER NOT NULL REFERENCES libraries (id) ON DELETE CASCADE,
    relative_path   TEXT    NOT NULL,  -- relative to Mods, or to Mods_Disabled when disabled = 1 (display casing)
    path_key        TEXT    NOT NULL,  -- relative_path.ToUpperInvariant(): the identity used for lookups
    disabled        INTEGER NOT NULL DEFAULT 0,  -- 1 = the file is in Mods_Disabled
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
    script_modules  TEXT,
    creator_id      INTEGER REFERENCES creators (id) ON DELETE SET NULL,
    first_seen_utc  INTEGER NOT NULL,
    last_seen_utc   INTEGER NOT NULL,
    removed_utc     INTEGER,
    UNIQUE (library_id, disabled, path_key)
) STRICT;

INSERT INTO files_new (id, library_id, relative_path, path_key, disabled, size_bytes, last_write_utc, kind, depth,
                       content_hash, category, cas_subcategory, hints, problems, error, resource_count, script_modules,
                       creator_id, first_seen_utc, last_seen_utc, removed_utc)
SELECT id, library_id, relative_path, path_key, 0, size_bytes, last_write_utc, kind, depth,
       content_hash, category, cas_subcategory, hints, problems, error, resource_count, script_modules,
       creator_id, first_seen_utc, last_seen_utc, removed_utc
FROM files;

DROP TABLE files;
ALTER TABLE files_new RENAME TO files;

-- DROP TABLE took the old indexes with it.
CREATE INDEX ix_files_category ON files (library_id, category, cas_subcategory);
CREATE INDEX ix_files_hash ON files (content_hash, size_bytes) WHERE content_hash IS NOT NULL;
CREATE INDEX ix_files_creator ON files (creator_id);
CREATE INDEX ix_files_last_seen ON files (library_id, last_seen_utc);
