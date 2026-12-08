# Slice 4.0l — backend speed (k6, before / after)

- **Date:** 2026-12-06, full dump, API in Release on the host, `next dev` running; `perf/k6/explore.js` + `paths.js`, 0 errors in every
  counted run. Each row ran under the same conditions; the first baseline (lanes building in parallel) is kept at the end for the record.
- **Changes** (lane `lane-perf`, FabricSuite patterns: GeoFabric version-keyed cache with single-flight, dedicated size-limited cache,
  several reads in one round trip): data version held in memory (5 s), artist detail in one batch, neighbourhood node set computed once,
  fewer round trips in search and `PersonalSession`, a result cache for neighbourhood / artist / paths / surprise (`Caching__Enabled`,
  `Caching__SizeLimitMegabytes`); Postgres `jit=off`, `random_page_cost=1.1`, `effective_cache_size=4GB`, `work_mem=16MB` (compose).

| p95 (ms) | Before (`32e4ea5`) | After, cache off | After + Postgres settings, cache off | After, cache on |
|---|---|---|---|---|
| search | 88.7 | 88.3 | 90.4 | 83.4 |
| neighbourhood | 29.5 | 23.4 | 22.7 | 7.1 |
| filtered | 31.4 | 23.3 | 22.8 | 25.3 |
| artist | 19.6 | 11.4 | 10.6 | 4.9 |
| surprise | 479 | 458 | 435 | 387 |
| paths | 255 | 278 | 274 | 1.7 |
| requests (explore) | 52,412 | 78,608 | 84,170 | 204,894 |

Reading the table:
- The SQL changes cut artist detail by ~45 % and the neighbourhood by ~20 %; the same run served 50–60 % more requests.
- The cache helps whatever repeats: the k6 path pairs repeat, so paths drop to ~2 ms; *Surprise me* draws a new seed per request and
  `filtered` varies its filters, so they mostly miss. A visitor's first touch of an artist or pair pays the cache-off numbers.
- The Postgres settings gave little here (within noise except surprise); kept because they are safe on SSD and stop JIT compile cost.
- Search and paths SQL were not changed (paths: parallel BFS batches and an in-memory search index are on the BACKLOG).
- The cached run needs `RateLimiting__PermitPerMinutePerIp=100000000`: at 3,400 requests/s the 100,000/min limit answered 429.

First baseline (busier machine): search 105.8, neighbourhood 51.1, filtered 53.3, artist 42.0, surprise 585.1, paths 278.0.
