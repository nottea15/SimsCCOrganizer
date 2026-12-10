-- Phase 8: resource conflicts the user marked "Not a problem" on the Problems screen. Remembered by the files'
-- names (not their paths or ids), so the decision survives moving, organizing or re-downloading the same files.
CREATE TABLE dismissed_conflicts (
    id          INTEGER PRIMARY KEY,
    library_id  INTEGER NOT NULL REFERENCES libraries(id) ON DELETE CASCADE,
    names_key   TEXT    NOT NULL,  -- ConflictGroup.NamesKey: the files' names, upper-cased, sorted, joined by '|'
    created_utc INTEGER NOT NULL,
    UNIQUE (library_id, names_key)
) STRICT;
