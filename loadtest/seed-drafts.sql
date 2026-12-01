-- Test data for the publish load test (R-06, D2). Not a Flyway migration: published drafts
-- can't be published again, so every run seeds a fresh batch, and sync and async get one each.
--
-- Inserts :n approved drafts with clean text (passes the profanity gate), titled
-- 'loadtest <batch> #<i>' so loadtest/e2e.sql can find the articles they become.
-- Prints one draft id per line. Run through psql with -v n=300 -v batch=<name>,
-- e.g. by demo/spm1-loadtest.sh.
--
-- EU / section 1 / journalist 1 exist in both the draft and the article databases.

INSERT INTO drafts
    (title, breadtext, location, section_id,
     created_by_journalist_id, last_edited_by_journalist_id,
     status, approved_by_journalist_id, approved_date)
SELECT
    'loadtest ' || :'batch' || ' #' || i,
    'Load test article number ' || i || ' in batch ' || :'batch' || '. Plain and polite text.',
    'EU', 1,
    1, 1,
    2, 5, now() -- 2 = Approved
FROM generate_series(1, :n) AS i
RETURNING id;
