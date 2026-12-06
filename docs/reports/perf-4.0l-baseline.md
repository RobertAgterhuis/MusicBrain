# Slice 4.0l — k6 baseline (before)

- **Date:** 2026-12-06, `phase-4` at `32e4ea5`, full dump, API in Release on the host (`dotnet run`), `next dev` and the browser running.
- **Note:** the machine was busier than at the Phase 3 gate (dev server, worktrees), so these numbers are higher than note 41's; the
  after-measurement runs under the same conditions.

| Scenario | p95 |
|---|---|
| search | 105.8 ms |
| neighbourhood | 51.1 ms |
| filtered | 53.3 ms |
| artist | 42.0 ms |
| surprise | 585.1 ms |
| paths | 278.0 ms |

`explore.js`: 35,737 requests, 0 errors; `paths.js`: 2,965 requests, 0 errors.
