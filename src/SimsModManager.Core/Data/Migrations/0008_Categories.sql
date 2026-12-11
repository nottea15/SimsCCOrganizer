-- Categories the user changed (design/categories.html). One table for all three steps of docs/PLAN_SORTING_FEATURES.md:
--   C: a built-in category renamed (builtin_key set, name and/or short_name set);
--   F: a category's own folder (folder, under Mods);
--   D: the user's own categories (builtin_key NULL, parent_id for a subcategory, color for a top-level one).
-- Only C writes rows so far; the other columns are here so F and D add no migration of their own to this table.
-- A built-in row with nothing left to say (no name, short name or folder) is deleted.
CREATE TABLE categories (
    id          INTEGER PRIMARY KEY,
    library_id  INTEGER NOT NULL REFERENCES libraries (id) ON DELETE CASCADE,
    builtin_key TEXT    NULL,     -- CategoryKey.Code: "CreateASim", "CreateASim/Hair"; NULL for the user's own
    parent_id   INTEGER NULL REFERENCES categories (id) ON DELETE CASCADE,
    name        TEXT    NULL,     -- label and folder name; NULL keeps the built-in one
    short_name  TEXT    NULL,     -- for {Cat}; top-level categories only
    color       TEXT    NULL,     -- "#RRGGBB", the user's own top-level categories only
    folder      TEXT    NULL,     -- the category's own folder, under Mods
    created_utc INTEGER NOT NULL,
    UNIQUE (library_id, builtin_key)
) STRICT;
