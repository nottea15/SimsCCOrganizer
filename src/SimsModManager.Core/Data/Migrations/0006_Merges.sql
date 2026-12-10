-- Phase 8: packages merged into one file. The originals are zipped in the app's merges folder
-- (%LocalAppData%\SimsModManager\merges\<merge_key>\originals.zip, with manifest.json), so an unmerge restores
-- them byte for byte even after the trash is emptied. A merge is live while its Merge batch is done, not undone and
-- not unmerged (MergeRepository.ListAsync finds the batches by their steps); its file is then found in the index by
-- hash, or at its own path once it changed (ActiveMerge.Find).
CREATE TABLE merges (
    id             INTEGER PRIMARY KEY,
    library_id     INTEGER NOT NULL REFERENCES libraries(id) ON DELETE CASCADE,
    merge_key      TEXT    NOT NULL UNIQUE,  -- the folder under merges\ (a GUID, no dashes)
    operation_id   INTEGER REFERENCES operations(id) ON DELETE SET NULL,  -- the Merge batch
    merged_path    TEXT    NOT NULL,         -- root-relative, where the merge put it ("Mods\CAS\x_merged.package")
    merged_hash    TEXT    NOT NULL,
    merged_size    INTEGER NOT NULL,
    created_utc    INTEGER NOT NULL
) STRICT;

CREATE INDEX ix_merges_library ON merges (library_id);

-- What went into each merge: the originals as they were, for the Merged view and the unmerge check.
CREATE TABLE merge_files (
    merge_id       INTEGER NOT NULL REFERENCES merges(id) ON DELETE CASCADE,
    relative_path  TEXT    NOT NULL,         -- root-relative, where it was (and where unmerge puts it back)
    content_hash   TEXT    NOT NULL,
    size_bytes     INTEGER NOT NULL,
    PRIMARY KEY (merge_id, relative_path)
) STRICT, WITHOUT ROWID;
