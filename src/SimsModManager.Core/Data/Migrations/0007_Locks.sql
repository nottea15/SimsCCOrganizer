-- Lock folders and files: Organize never moves a locked file and never removes a locked folder.
-- A folder is remembered by its path under Mods: nothing in the app moves a folder, so the path stays right (a folder
-- moved in Explorer is reported as missing). A file is remembered by its row, which keeps its id through the app's
-- own moves (disable, enable, organize), so the lock follows the file.
CREATE TABLE locked_folders (
    id            INTEGER PRIMARY KEY,
    library_id    INTEGER NOT NULL REFERENCES libraries (id) ON DELETE CASCADE,
    relative_path TEXT    NOT NULL,  -- under Mods, as the user saw it ("My Hair Collection\Long")
    path_key      TEXT    NOT NULL,  -- IdentityKey.Of(relative_path)
    created_utc   INTEGER NOT NULL,
    UNIQUE (library_id, path_key)
) STRICT;

CREATE TABLE locked_files (
    file_id     INTEGER PRIMARY KEY REFERENCES files (id) ON DELETE CASCADE,
    created_utc INTEGER NOT NULL
) STRICT;
