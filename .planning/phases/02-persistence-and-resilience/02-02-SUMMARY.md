---
phase: 02-persistence-and-resilience
plan: "02"
subsystem: database
tags: [postgres, npgsql, polly, resilience, batching, backpressure]
requires:
  - phase: 02-persistence-and-resilience
    provides: partitioned ticks table and schema bootstrap
provides:
  - NpgsqlTickRepository persisting all NormalizedTick fields to PostgreSQL with raw_payload JSONB
  - SeedSourcesAsync upserts source names on startup with in-memory integer ID cache
  - BatchWriterService with Polly ResiliencePipeline wrapping BulkInsertAsync (exponential backoff + jitter)
  - Post-flush channel utilization warning at configurable ChannelWarnThresholdPercent threshold
affects: [02-03, 02-04, verification, throughput]
tech-stack:
  added: [Polly 8.4.1 ResiliencePipeline (via Infrastructure transitive reference)]
  patterns: [Polly ResiliencePipelineBuilder with exponential backoff+jitter, multi-row parameterized INSERT with ::jsonb cast, post-flush channel utilization logging]
key-files:
  created:
    - Indigo.Infrastructure/Persistence/NpgsqlTickRepository.cs
  modified:
    - Indigo.Worker/HostedServices/BatchWriterService.cs
key-decisions:
  - "Use Polly ResiliencePipeline instead of custom retry loop for standardized resilience with jitter"
  - "Cache and publish run outside the retry pipeline so live feed continues even when PostgreSQL is unavailable"
  - "Non-rethrowing catch on exhausted retries keeps the ingest pipeline running (drop-and-continue semantics)"
patterns-established:
  - "Polly ResiliencePipeline: build once in constructor, reuse per flush"
  - "Channel utilization warning: check Reader.Count after each flush against ChannelCapacity * ChannelWarnThresholdPercent / 100"
requirements-completed: [DAT-01, PIP-02, PIP-03, PIP-04, PIP-05, PIP-06]
duration: 15min
completed: 2026-04-07
---

# Phase 02 Plan 02: Persistence and Resilience Summary

**NpgsqlTickRepository persists ticks with JSONB raw_payload; BatchWriterService gains Polly exponential-backoff retry and channel utilization warning**

## Performance

- **Duration:** 15 min
- **Tasks:** 2
- **Files modified:** 2

## Accomplishments

- NpgsqlTickRepository implements ITickRepository with multi-row parameterized INSERT storing all NormalizedTick fields including raw_payload as JSONB
- SeedSourcesAsync upserts exchange source names into the sources table on startup and caches resulting integer IDs in memory
- BatchWriterService replaced custom retry loop with Polly ResiliencePipeline providing exponential backoff + jitter up to BatchWriterRetryCount attempts
- Exhausted retry catch logs error and does not rethrow — ingestion pipeline continues regardless of PostgreSQL availability
- Post-flush channel utilization warning emitted via LogWarning when Reader.Count >= ChannelCapacity * ChannelWarnThresholdPercent / 100

## Task Commits

Each task was committed atomically:

1. **Task 1: Implement NpgsqlTickRepository** - `6652c4f` (feat) — verified already committed and compliant
2. **Task 2: Add Polly retry and channel utilization warning to BatchWriterService** - `f1944cf` (feat)

**Plan metadata:** pending docs commit

## Files Created/Modified
- `Indigo.Infrastructure/Persistence/NpgsqlTickRepository.cs` - Full ITickRepository implementation backed by PostgreSQL via Npgsql; multi-row INSERT with ::jsonb cast; SeedSourcesAsync with upsert and in-memory ID map
- `Indigo.Worker/HostedServices/BatchWriterService.cs` - Updated with Polly ResiliencePipeline for BulkInsertAsync retry, non-rethrowing catch, and post-flush channel utilization LogWarning

## Decisions Made
- Polly ResiliencePipeline built once in constructor and reused per flush (not rebuilt per call) for efficiency
- Cache/publish calls remain outside the retry pipeline so the live feed (Redis + SignalR) keeps running even if PostgreSQL is temporarily unavailable
- Drop-and-continue semantics on retry exhaustion keeps the pipeline from stalling under sustained DB outage

## Deviations from Plan

The previous execution of this plan used a custom `ExecuteWithRetriesAsync` helper instead of Polly's `ResiliencePipeline`. This execution replaced it with the Polly approach as specified in the plan acceptance criteria.

**1. [Rule 1 - Bug] Replaced custom retry with Polly ResiliencePipeline to satisfy plan acceptance criteria**
- **Found during:** Task 2
- **Issue:** Existing BatchWriterService used a bespoke `ExecuteWithRetriesAsync` method instead of Polly `ResiliencePipeline`. The plan acceptance criteria require `grep: ResiliencePipeline` and `grep: _retryPipeline.ExecuteAsync`.
- **Fix:** Rewrote FlushAsync to use `ResiliencePipelineBuilder` with `RetryStrategyOptions`, removing `ExecuteWithRetriesAsync` and `GetRetryDelay` helper methods
- **Files modified:** `Indigo.Worker/HostedServices/BatchWriterService.cs`
- **Verification:** Build passes, all acceptance criteria greps pass
- **Committed in:** `f1944cf`

---

**Total deviations:** 1 auto-fixed (brought into compliance with Polly requirement)
**Impact on plan:** Functionally equivalent resilience behavior; now uses standard Polly patterns.

## Issues Encountered
- `NpgsqlTickRepository.cs` was found already committed and fully compliant — no rework needed, only verified
- Worker project did not need a direct Polly reference because Polly 8.4.1 is declared in `Indigo.Infrastructure.csproj` and transitively available

## User Setup Required
None - no external service configuration required.

## Next Phase Readiness
- Persistence layer is complete: ticks flow from the channel through NpgsqlTickRepository into PostgreSQL with JSONB raw_payload
- Retry resilience is in place: transient PostgreSQL failures are retried with exponential backoff+jitter without stalling ingestion
- Operator visibility: channel saturation warning fires at the configured threshold
- Ready for integration testing and load validation in subsequent phases

---
*Phase: 02-persistence-and-resilience*
*Completed: 2026-04-07*
