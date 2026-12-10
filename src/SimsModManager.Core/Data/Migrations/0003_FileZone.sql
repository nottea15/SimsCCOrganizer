-- Phase 7: where each file was downloaded or extracted from (its Zone.Identifier stream), for creator detection.
-- Plain ADD COLUMN: nullable columns without constraints need no table rebuild. LibraryIndexer.IndexVersion 2
-- makes the next scan re-inspect every file, which fills them.
ALTER TABLE files ADD COLUMN zone_host_url TEXT;
ALTER TABLE files ADD COLUMN zone_referrer_url TEXT;