---
phase: 03-api-and-real-time-delivery
plan: "01"
subsystem: api
tags: [dotnet, aspnet, signalr, testing, xunit, mvc-testing, webapplicationfactory]

requires:
  - phase: 02-persistence-and-resilience
    provides: ITickCache, ISchemaManager, IConnectionMultiplexer wired in infrastructure DI

provides:
  - REST endpoint contract explicitly covered by integration-style tests
  - ApiTestHostFactory for booting Indigo.Api in tests without live Redis or PostgreSQL
  - Phase 03 API surface verified: /api/health, /api/quotes/latest, /swagger

affects:
  - 03-02-PLAN.md (SignalR/real-time delivery can rely on the test host pattern)

tech-stack:
  added:
    - Microsoft.AspNetCore.Mvc.Testing 8.0.0
  patterns:
    - WebApplicationFactory<Program> test host with NSubstitute fakes replacing ITickCache, ISchemaManager, IConnectionMultiplexer
    - public partial class Program for WebApplicationFactory entry point discovery
    - IClassFixture for shared default factory; fresh factory per test for seeded data

key-files:
  created:
    - Indigo.Tests/Api/ApiTestHostFactory.cs
    - Indigo.Tests/Api/ApiEndpointsTests.cs
  modified:
    - Indigo.Api/Program.cs
    - Indigo.Tests/Indigo.Tests.csproj

key-decisions:
  - "Add public partial class Program to Program.cs to enable WebApplicationFactory<Program> in tests"
  - "Use single parameterless constructor on ApiTestHostFactory (xUnit IClassFixture constraint) with WithSeedTicks fluent method for data seeding"
  - "Remove all IHostedService registrations in test host to prevent ApiBootstrapService and RedisSubscriberService from reaching live infrastructure"

patterns-established:
  - "Test host pattern: WebApplicationFactory<Program> with full infrastructure replacement for API integration tests"
  - "ApiTestHostFactory.WithSeedTicks() for per-test cache seeding without breaking IClassFixture constraint"

requirements-completed:
  - API-02
  - API-03
  - API-04

duration: 4min
completed: 2026-04-08
---

# Phase 3 Plan 01: API Endpoint Contract and Integration Tests Summary

**REST API surface verified with WebApplicationFactory-based tests covering /api/health, /api/quotes/latest (sorted), and /swagger without live Redis or PostgreSQL**

## Performance

- **Duration:** ~4 min
- **Started:** 2026-04-08T20:35:32Z
- **Completed:** 2026-04-08T20:39:13Z
- **Tasks:** 2
- **Files modified:** 4

## Accomplishments

- Exposed `public partial class Program` in Program.cs to unlock `WebApplicationFactory<Program>` test hosting
- Created `ApiTestHostFactory` that replaces all live-infrastructure services (NpgsqlDataSource, IConnectionMultiplexer, ISchemaManager, ITickCache, ITickRepository, ITickPublisher, hosted services) with NSubstitute fakes
- Added 3 passing integration-style tests: health check (200 + `"status":"healthy"`), latest quotes (200 + sort order asserted), and Swagger (200 or redirect)

## Task Commits

1. **Task 1: Make the API route contract explicit and test-friendly** - `73c1258` (feat)
2. **Task 2: Add API endpoint tests for health, latest snapshot, and Swagger** - `a5137e7` (feat)

**Plan metadata:** (docs commit follows)

## Files Created/Modified

- `Indigo.Api/Program.cs` - Added `public partial class Program { }` for WebApplicationFactory entry point
- `Indigo.Tests/Indigo.Tests.csproj` - Added `Microsoft.AspNetCore.Mvc.Testing` 8.0.0 package reference
- `Indigo.Tests/Api/ApiTestHostFactory.cs` - WebApplicationFactory<Program> test host with full infrastructure isolation
- `Indigo.Tests/Api/ApiEndpointsTests.cs` - Integration tests for /api/health, /api/quotes/latest, /swagger

## Decisions Made

- Used `public partial class Program` over a separate host builder abstraction — minimal change, standard pattern for Minimal API test hosting
- xUnit `IClassFixture` requires a single parameterless constructor; used `WithSeedTicks()` fluent method to allow per-test seeding without factory subclasses
- Removed all `IHostedService` registrations (not just `ApiBootstrapService` and `RedisSubscriberService`) to prevent any background service from reaching live infra during test boot

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 1 - Bug] Added missing `using Microsoft.Extensions.Hosting` to ApiTestHostFactory**
- **Found during:** Task 2 (first build of ApiTestHostFactory.cs)
- **Issue:** `IHostedService` type not resolved without the hosting namespace
- **Fix:** Added `using Microsoft.Extensions.Hosting;`
- **Files modified:** Indigo.Tests/Api/ApiTestHostFactory.cs
- **Verification:** Project compiled successfully after fix
- **Committed in:** a5137e7 (Task 2 commit)

**2. [Rule 1 - Bug] Fixed xUnit IClassFixture single constructor constraint**
- **Found during:** Task 2 (first test run)
- **Issue:** xUnit raised "may only define a single public constructor" when factory had two overloads; initial optional-parameter constructor was also rejected ("unresolved constructor arguments")
- **Fix:** Changed to single parameterless constructor with `WithSeedTicks()` fluent method; updated `GetQuotesLatest` test to create its own `await using var seededFactory`
- **Files modified:** Indigo.Tests/Api/ApiTestHostFactory.cs, Indigo.Tests/Api/ApiEndpointsTests.cs
- **Verification:** All 3 tests pass
- **Committed in:** a5137e7 (Task 2 commit)

---

**Total deviations:** 2 auto-fixed (both Rule 1 - bug)
**Impact on plan:** Both fixes necessary for compilation and test execution. No scope creep.

## Issues Encountered

None beyond the two auto-fixed constructor issues above.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- Phase 03 REST API surface is contract-tested and ready for frontend consumption
- ApiTestHostFactory pattern is available for reuse in Phase 03 Plan 02 (SignalR/real-time delivery tests)
- No blockers

## Self-Check: PASSED

All files verified present. All commits verified in git history.

---
*Phase: 03-api-and-real-time-delivery*
*Completed: 2026-04-08*
