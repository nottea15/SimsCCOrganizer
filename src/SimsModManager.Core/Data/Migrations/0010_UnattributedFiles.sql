-- Creator review: files the user took away from a creator with "Move to Unknown". The detector gives these file
-- names no creator at all, whatever their name, folder or zip says. By file name (ignoring case), like the review's
-- FileName rules, so the choice survives rescans, organizing and moving by hand. A file name is either here or in
-- a FileName rule, never both: the repository removes one when it writes the other.
-- file_key is the trimmed name in upper case (invariant), computed in C# because SQLite's NOCASE folds only A-Z;
-- its UNIQUE index keeps one row per file name.
CREATE TABLE unattributed_files (
    id          INTEGER PRIMARY KEY,
    file_name   TEXT    NOT NULL,
    file_key    TEXT    NOT NULL,
    created_utc INTEGER NOT NULL
) STRICT;

CREATE UNIQUE INDEX ux_unattributed_files_key ON unattributed_files (file_key);
