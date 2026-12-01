-- End-to-end time for one load-test batch (R-27), run against articledb-eu.
--
-- e2e = stored_at - publish_date: from PublishService building the event to the article row
-- being written. For sync that is inside the request; for async it includes the time on the
-- queue. span = first publish to last article stored: how long the whole batch took to land.
--
-- Prints: stored|e2e_p50_ms|e2e_p95_ms|span_ms   (run with -v batch=<name>)

SELECT
    count(*),
    coalesce(round(percentile_cont(0.5) WITHIN GROUP
        (ORDER BY extract(epoch FROM stored_at - publish_date) * 1000)), 0),
    coalesce(round(percentile_cont(0.95) WITHIN GROUP
        (ORDER BY extract(epoch FROM stored_at - publish_date) * 1000)), 0),
    coalesce(round(extract(epoch FROM max(stored_at) - min(publish_date)) * 1000), 0)
FROM articles
WHERE title LIKE 'loadtest ' || :'batch' || ' #%';
