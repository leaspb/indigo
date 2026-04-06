---
phase: 02-persistence-and-resilience
plan: 05
subsystem: testing
tags: [polly, resilience, batch-writer, xunit, dotnet]

# Dependency graph
requires:
  - phase: 02-persistence-and-resilience
    provides: BatchWriterService with Polly retry pipeline and FlushAsync drop-and-continue semantics
provides:
  - BatchWriterService guards against zero-retry configuration (pass-through pipeline when BatchWriterRetryCount = 0)
  - ExecuteAsync_ContinuesAfterRetriesAreExhausted asserts correct design: cache receives ticks even when DB write fails
  - Both BatchWriterServiceTests pass (2/2)
affects: [02-persistence-and-resilience, pipeline-resilience, batch-writer]

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "Guard Polly ResiliencePipelineBuilder.AddRetry with BatchWriterRetryCount >= 1 to allow zero-retry pass-through"

key-files:
  created: []
  modified:
    - Indigo.Worker/HostedServices/BatchWriterService.cs
    - Indigo.Tests/Worker/BatchWriterServiceTests.cs

key-decisions:
  - "When BatchWriterRetryCount = 0 the pipeline is a no-op pass-through; AddRetry is only called when count >= 1 to avoid Polly ValidationException"
  - "Cache and publish always run outside the retry pipeline so the live feed continues even when PostgreSQL is unavailable — assertion updated to match this design"

patterns-established:
  - "Guard ResiliencePipelineBuilder strategy additions against invalid/zero configuration values"

requirements-completed: [PIP-05]

# Metrics
duration: 5min
completed: 2026-04-07
---

# Phase 02 Plan 05: BatchWriterService Gap Closure Summary

**Polly pipeline guarded against zero-retry config, and cache assertion corrected to match the documented drop-and-continue design: both BatchWriterServiceTests pass 2/2**

## Performance

- **Duration:** ~5 min
- **Started:** 2026-04-07T00:00:00Z
- **Completed:** 2026-04-07T00:05:00Z
- **Tasks:** 2
- **Files modified:** 2

## Accomplishments
- BatchWriterService now constructs without error when BatchWriterRetryCount = 0 by wrapping AddRetry in a guard
- Inverted test assertion fixed: `DoesNotContain` replaced with `Contains` to correctly verify that cache/publish always runs outside the retry pipeline
- Both BatchWriterServiceTests pass: `ExecuteAsync_ContinuesAfterRetriesAreExhausted` and `ExecuteAsync_LogsWarning_WhenChannelUtilizationStaysAboveThresholdAfterFlush`

## Task Commits

Each task was committed atomically:

1. **Task 1: Guard Polly pipeline construction against zero-retry configuration** - `07c3dd7` (fix)
2. **Task 2: Fix inverted cache assertion and confirm test intent matches design** - `e751ac4` (test)

**Plan metadata:** (see final docs commit below)

## Files Created/Modified
- `Indigo.Worker/HostedServices/BatchWriterService.cs` - Added `BatchWriterRetryCount >= 1` guard around `AddRetry`; pipeline is pass-through when count is 0
- `Indigo.Tests/Worker/BatchWriterServiceTests.cs` - Changed `DoesNotContain` to `Contains` for firstTick cache assertion

## Decisions Made
- When BatchWriterRetryCount = 0, Polly's `AddRetry` must be skipped entirely; calling it with `MaxRetryAttempts = 0` throws a `ValidationException` at construction time
- The correct design is that cache and publish always run outside the retry pipeline — `FlushAsync` only catches DB-write failures, so the live feed remains available during a PostgreSQL outage

## Deviations from Plan
None — plan executed exactly as written.

## Issues Encountered
None — both fixes were straightforward one-line or small-block changes exactly as specified in the plan.

## User Setup Required
None - no external service configuration required.

## Next Phase Readiness
- PIP-05 fully satisfied: retry pipeline present, exhausted failures logged, ingestion continues
- Both BatchWriterServiceTests pass with 0 failures
- Phase 02 gap closure complete; ready for phase transition or further verification

---
*Phase: 02-persistence-and-resilience*
*Completed: 2026-04-07*
