-- When the article row was written, set by the database itself.
--
-- Used to measure end-to-end time for the sync/async publish demo (R-27):
-- stored_at - publish_date = time from the publish call to the article being stored.
-- publish_date is set by PublishService when it builds the event; both clocks are on the same
-- host in the demo, so clock skew is not a concern there.
--
-- Expand-only and backward compatible: the column has a default, so no code writes it and the
-- previous ArticleService image keeps working against this schema. Contrast with V3 and V5,
-- which removed or changed columns the old image depends on and so block an image rollback.
-- Existing rows get the time of the migration (now() is evaluated once per transaction).
ALTER TABLE articles
    ADD COLUMN stored_at TIMESTAMPTZ NOT NULL DEFAULT now();
