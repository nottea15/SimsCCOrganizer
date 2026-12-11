-- Files the user put in another category (Feature D, "Move to category…"). By file row, like locked files, so the
-- choice follows the app's own moves (organize, disable, enable). The category is a row of `categories`: one of the
-- user's own, or a built-in one (its row is kept while a file or a subcategory of the user's points at it). Deleting
-- one of the user's categories deletes its assignments, and its files go back to what was detected.
-- `categories.color` holds a colour family name (CategoryColors: "teal", "violet", …), not "#RRGGBB".
CREATE TABLE category_assignments (
    file_id     INTEGER PRIMARY KEY REFERENCES files (id) ON DELETE CASCADE,
    category_id INTEGER NOT NULL REFERENCES categories (id) ON DELETE CASCADE,
    created_utc INTEGER NOT NULL
) STRICT;

CREATE INDEX category_assignments_category ON category_assignments (category_id);
