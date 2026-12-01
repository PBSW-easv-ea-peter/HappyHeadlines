// k6 load test of the publish flow, sync vs async (spm 1, R-07).
//
// Every iteration publishes one unique, approved draft (seeded by loadtest/seed-drafts.sql),
// so no request ever hits "already published" (409). The variant is read from the response
// ("variant": "Sync"/"Async"), not assumed, so a mode switch during a run shows up in the
// results (R-05).
//
// Started by demo/spm1-*.sh in a grafana/k6 container on the app network. Environment:
//   IDS_FILE     file with one draft id per line (required)
//   RESULT_NAME  name of the result files written to /loadtest/results (required)
//   MODE         iterations (default): closed model, VUS users publish all ids as fast as they can
//                rate: open model, RATE requests/s for DURATION - used for the mid-run switch
//   VUS, RATE, DURATION, BASE_URL
//
// Throughput = publish requests per second answered, not articles stored per second (see R-27).

import http from 'k6/http';
import { check } from 'k6';
import exec from 'k6/execution';
import { SharedArray } from 'k6/data';
import { Counter, Trend } from 'k6/metrics';

const ids = new SharedArray('draft ids', () =>
    open(__ENV.IDS_FILE).split('\n').map((line) => line.trim()).filter((line) => line.length > 0));

const BASE_URL = __ENV.BASE_URL || 'http://publishservice:8084';
const MODE = __ENV.MODE || 'iterations';
const VUS = parseInt(__ENV.VUS || '20', 10);
const RATE = parseInt(__ENV.RATE || '10', 10);
const DURATION = __ENV.DURATION || '40s';

// Response time per variant, only for successful publishes.
const syncDuration = new Trend('publish_sync', true);
const asyncDuration = new Trend('publish_async', true);
const conflicts = new Counter('publish_conflicts'); // 409: draft not publishable - must stay 0
const failures = new Counter('publish_failures');   // anything other than 201/202

export const options = {
    scenarios: {
        publish: MODE === 'rate'
            ? {
                executor: 'constant-arrival-rate',
                rate: RATE,
                timeUnit: '1s',
                duration: DURATION,
                preAllocatedVUs: VUS,
                maxVUs: VUS * 5,
            }
            : {
                executor: 'shared-iterations',
                vus: VUS,
                iterations: ids.length,
                maxDuration: '10m',
            },
    },
    summaryTrendStats: ['count', 'med', 'p(95)'],
};

export default function () {
    const id = ids[exec.scenario.iterationInTest];
    if (!id) {
        return; // rate mode ran out of seeded drafts
    }

    const res = http.post(`${BASE_URL}/api/v1/publish-draft/${id}`, null, { tags: { name: 'publish' } });

    const ok = check(res, { 'published (201/202)': (r) => r.status === 201 || r.status === 202 });
    if (!ok) {
        failures.add(1);
        if (res.status === 409) {
            conflicts.add(1);
        }
        return;
    }

    let variant = '';
    try {
        variant = res.json('variant');
    } catch (_) {
        // not JSON - counted as async below would be wrong, so skip it
        return;
    }
    (variant === 'Sync' ? syncDuration : asyncDuration).add(res.timings.duration);
}

function trend(metrics, name) {
    const values = metrics[name] ? metrics[name].values : {};
    return {
        count: values.count || 0,
        p50: Math.round(values.med || 0),
        p95: Math.round(values['p(95)'] || 0),
    };
}

function counter(metrics, name) {
    return metrics[name] ? metrics[name].values.count : 0;
}

// Replaces k6's default summary: a short table for the terminal (and the video), a JSON file,
// and a one-line .row file the demo scripts read without needing jq.
export function handleSummary(data) {
    const m = data.metrics;
    const result = {
        mode: MODE,
        requests: counter(m, 'http_reqs'),
        durationSeconds: +(data.state.testRunDurationMs / 1000).toFixed(1),
        throughput: +(m.http_reqs ? m.http_reqs.values.rate : 0).toFixed(1),
        failures: counter(m, 'publish_failures'),
        conflicts: counter(m, 'publish_conflicts'),
        sync: trend(m, 'publish_sync'),
        async: trend(m, 'publish_async'),
    };

    const lines = [
        '',
        `  requests ${result.requests} in ${result.durationSeconds}s  ->  ${result.throughput} publish req/s`,
        `  failures ${result.failures}  (409 conflicts: ${result.conflicts})`,
        `  variant   count    p50 ms   p95 ms`,
        `  Sync    ${String(result.sync.count).padStart(7)} ${String(result.sync.p50).padStart(9)} ${String(result.sync.p95).padStart(8)}`,
        `  Async   ${String(result.async.count).padStart(7)} ${String(result.async.p50).padStart(9)} ${String(result.async.p95).padStart(8)}`,
        '',
    ];

    const row = [
        result.requests, result.durationSeconds, result.throughput, result.failures, result.conflicts,
        result.sync.count, result.sync.p50, result.sync.p95,
        result.async.count, result.async.p50, result.async.p95,
    ].join('|');

    return {
        stdout: lines.join('\n') + '\n',
        [`/loadtest/results/${__ENV.RESULT_NAME}.json`]: JSON.stringify(result, null, 2),
        [`/loadtest/results/${__ENV.RESULT_NAME}.row`]: row + '\n',
    };
}
