-- Phase 7: names the user marked "Not a creator" in the creator review. The detector never uses them as a
-- creator again (the files fall back to their next clue or to Unknown). Shared by all libraries, like creators.
CREATE TABLE ignored_creator_names (
    id          INTEGER PRIMARY KEY,
    name        TEXT    NOT NULL,
    name_key    TEXT    NOT NULL UNIQUE,  -- CreatorNames.KeyOf(name)
    created_utc INTEGER NOT NULL
) STRICT;
