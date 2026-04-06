---
phase: 03-api-and-real-time-delivery
plan: "02"
subsystem: api
tags: [dotnet, signalr, redis, xunit, nsubstitute, testing, real-time]

requires:
  - phase: 03-api-and-real-time-delivery
    provides: ApiTestHostFactory for booting Indigo.Api in tests without live Redis or PostgreSQL

provides:
  - TickHub.OnTick and TickHub.OnExchangeStatus public string constants as single source of truth for SignalR event names
  - RedisSubscriberService uses TickHub constants instead of duplicated string literals
  - ApiSignalRHostTests: host-level verification that /hub/negotiate is reachable
  - RedisSubscriberServiceTests: automated coverage for tick forwarding, exchange-status forwarding, and malformed-payload tolerance

affects:
  - Frontend phase (UI can rely on stable OnTick/OnExchangeStatus event name contract)

tech-stack:
  added: []
  patterns:
    - "Assert on IClientProxy.SendCoreAsync (not the SendAsync extension method) when verifying SignalR client calls with NSubstitute"
    - "IHubClients (non-generic) is the correct substitute type for IHubContext<THub>.Clients"
    - "Capture Redis SubscribeAsync handler via NSubstitute .When().Do() to drive inline unit tests without live Redis"

key-files:
  created:
    - Indigo.Tests/Api/ApiSignalRHostTests.cs
    - Indigo.Tests/Api/RedisSubscriberServiceTests.cs
  modified:
    - Indigo.Api/Hubs/TickHub.cs
    - Indigo.Api/HostedServices/RedisSubscriberService.cs

key-decisions:
  - "Add TickHub.OnTick and TickHub.OnExchangeStatus as public constants to eliminate duplicated string literals"
  - "Assert on IClientProxy.SendCoreAsync (not SendAsync extension) because NSubstitute cannot intercept extension method calls"
  - "Use IHubClients (non-generic) as the substitute type for IHubContext<TickHub>.Clients to avoid type mismatch"

patterns-established:
  - "SignalR event name constants pattern: define string constants in Hub class, reference from subscriber"
  - "Redis subscriber testing: use When().Do() on ISubscriber.SubscribeAsync to capture and invoke handler synchronously in tests"

requirements-completed:
  - API-01
  - API-05

duration: 3min
completed: 2026-04-08
---

# Phase 3 Plan 02: SignalR Event Contract and Live-Delivery Tests Summary

**SignalR event names promoted to TickHub constants, Redis subscriber tests proving tick/exchange-status forwarding and malformed-payload fault tolerance with NSubstitute and no live infrastructure**

## Performance

- **Duration:** ~3 min
- **Started:** 2026-04-08T20:41:26Z
- **Completed:** 2026-04-08T20:44:28Z
- **Tasks:** 2
- **Files modified:** 4

## Accomplishments

- Added `TickHub.OnTick` and `TickHub.OnExchangeStatus` public string constants to `TickHub.cs`, establishing a single source of truth for SignalR event names
- Updated `RedisSubscriberService` to use `TickHub.OnTick` and `TickHub.OnExchangeStatus` constants instead of raw string literals
- Created `ApiSignalRHostTests` that verifies `/hub/negotiate` returns a non-404 response, proving the SignalR hub is mapped
- Created `RedisSubscriberServiceTests` with 4 passing tests covering tick forwarding, exchange-status forwarding, and malformed-payload tolerance for both channels

## Task Commits

1. **Task 1: Make SignalR event names explicit constants in TickHub** - `d3a43f9` (feat)
2. **Task 2: Add live-delivery tests for SignalR hub and Redis subscriber** - `a68ced9` (feat)

**Plan metadata:** (docs commit follows)

## Files Created/Modified

- `Indigo.Api/Hubs/TickHub.cs` - Added `public const string OnTick` and `public const string OnExchangeStatus`
- `Indigo.Api/HostedServices/RedisSubscriberService.cs` - Updated `SendAsync` calls to use `TickHub.OnTick` and `TickHub.OnExchangeStatus` constants
- `Indigo.Tests/Api/ApiSignalRHostTests.cs` - Host-level test verifying `/hub/negotiate` is reachable (non-404)
- `Indigo.Tests/Api/RedisSubscriberServiceTests.cs` - Unit tests for subscriber forwarding and malformed-payload tolerance

## Decisions Made

- Used `IClientProxy.SendCoreAsync` instead of `SendAsync` in assertions — `SendAsync` is an extension method that NSubstitute cannot intercept; `SendCoreAsync` is the actual virtual method on the interface
- Used `IHubClients` (non-generic) as the substitute type for `IHubContext<TickHub>.Clients` — the generic `IHubClients<IClientProxy>` produces a type mismatch since the property returns the non-generic form
- Captured Redis subscriber handlers via `When().Do()` on `ISubscriber.SubscribeAsync` to allow direct invocation from tests without starting a real Redis connection

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 1 - Bug] Fixed NSubstitute IHubClients type mismatch**
- **Found during:** Task 2 (first test run)
- **Issue:** `IHubContext<TickHub>.Clients` property returns `IHubClients` (non-generic); substituting `IHubClients<IClientProxy>` caused `CouldNotSetReturnDueToTypeMismatchException`
- **Fix:** Changed substitute type from `IHubClients<IClientProxy>` to `IHubClients`
- **Files modified:** Indigo.Tests/Api/RedisSubscriberServiceTests.cs
- **Verification:** All 5 tests pass
- **Committed in:** a68ced9 (Task 2 commit)

**2. [Rule 1 - Bug] Fixed NSubstitute redundant argument matcher for SendAsync**
- **Found during:** Task 2 (second test run after fix 1)
- **Issue:** Asserting `Received().SendAsync(...)` with `Arg.Any<>` raised `RedundantArgumentMatcherException` because `SendAsync` is an extension method dispatching to `SendCoreAsync`; NSubstitute cannot intercept extension methods
- **Fix:** Changed all assertions to use `SendCoreAsync(string, object[], CancellationToken)` — the actual virtual interface method
- **Files modified:** Indigo.Tests/Api/RedisSubscriberServiceTests.cs
- **Verification:** All 5 tests pass
- **Committed in:** a68ced9 (Task 2 commit)

---

**Total deviations:** 2 auto-fixed (both Rule 1 - bug)
**Impact on plan:** Both fixes necessary for test compilation and correctness. No scope creep.

## Issues Encountered

Two NSubstitute-specific issues discovered during test writing, both resolved inline:
1. Wrong generic type on `IHubClients` substitute
2. Extension method intercept limitation — switched to `SendCoreAsync`

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- Phase 03 live-delivery contract is fully tested: hub exposure, tick stream, exchange-status stream, and malformed-payload fault tolerance all covered
- `TickHub.OnTick` and `TickHub.OnExchangeStatus` constants are stable reference points for the frontend phase
- No blockers

## Self-Check: PASSED

All files verified present. All commits verified in git history.

---
*Phase: 03-api-and-real-time-delivery*
*Completed: 2026-04-08*
