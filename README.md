# Inventory Aggregation Service

A small .NET 11 minimal-API service. It reads every inventory record from the (paginated, not perfectly well-behaved)
Inventory API, aggregates them by category, and exposes the result through one `GET` endpoint of its own.

The aggregation is simple. The effort went into **getting a complete and correct dataset** out of the upstream API and
into **being explicit about what was and was not read**: structural problems fail the request, while content-quality
problems (invalid records, short pages) are counted and reported in the response. See
[How completeness and page integrity are handled](#how-completeness-and-page-integrity-are-handled).

## Prerequisites

* .NET 11 SDK (`11.0.100` or newer within 11.0.x), pinned in `global.json` (`rollForward: latestFeature`). `global.json` also
  opts `dotnet test` into the **Microsoft Testing Platform** runner that xunit.v3 4.x requires. The projects target `net11.0`,
  so no other runtime needs to be installed.
* The Inventory API base URL and API key from your assignment email.

## Configure

| Setting | Where | Notes |
|---|---|---|
| `InventoryApi:BaseUrl` | `src/InventoryAggregation.Api/appsettings.json` | Replace the `REPLACE-WITH-INVENTORY-API-HOST` placeholder. Must be `https` (`http` allowed only for loopback). |
| `InventoryApi:ApiKey` | **user-secrets or environment variable - never a file in the repo** | Required; the app refuses to start without it. |
| `InventoryApi:ApiKeyHeaderName` | `appsettings.json` | Defaults to `X-Api-Key`. **Adjust to whatever header your assignment email specifies.** |
| `Authentication:Authority` | `appsettings.json` | OIDC / OAuth 2.0 issuer URL used to validate Bearer JWTs. Must be https (http only for loopback). |
| `Authentication:Audience` | `appsettings.json` | Expected `aud` claim identifying this API (defaults to `inventory-aggregation-api`). |
| `Authentication:RequiredScope` | `appsettings.json` | Scope required by the `InventoryRead` policy (`scope` or `scp` claim; defaults to `inventory.read`). |

Set the API key (pick one):
#### ![Bash](assets/bash-title.svg)
```bash
# user-secrets (development)
dotnet user-secrets set "InventoryApi:ApiKey" "<your key>" --project src/InventoryAggregation.Api

# environment variable (any environment); double underscore = ':'
export InventoryApi__ApiKey="<your key>"          # bash/zsh
$env:InventoryApi__ApiKey = "<your key>"          # PowerShell
```

Every other setting (page size, concurrency, retry/timeout/circuit-breaker values, cache duration) is documented in
`Configuration/InventoryApiOptions.cs` and validated at startup, so a bad value fails fast with a clear message.
The ones that change behaviour you can observe:

| `InventoryApi:` setting | Default | Effect |
|---|---|---|
| `CacheDuration` | `00:05:00` | How long a retrieved dataset is served as fresh. `00:00:00` disables caching. |
| `MaxStale` | `00:00:00` (`00:15:00` in `appsettings.json`) | After a failed rebuild, the last good dataset may be served for this long past `CacheDuration`; the response then has `summary.isStale = true`. Zero = a failed rebuild fails the request. Must be zero when `CacheDuration` is zero (checked at startup): with caching off there is never a previous dataset to serve. |
| `FailureRetryDelay` | `00:00:30` | Cooldown after a failed rebuild (negative caching). During it, requests do not re-attempt the upstream: they get the stale dataset when `MaxStale` allows, otherwise they fail immediately with the same status as the original failure (`502`/`503`/`504`). Zero disables the cooldown. A recovered upstream may therefore go unnoticed for up to this long. |
| `OverallTimeout` | `00:00:30` | Hard deadline for retrieving every page including retries; exceeding it is a `504`. |
| `AllowLenientDuplicates` | `false` | When `true`, conflicting records with the same id are resolved by keeping the newest `lastUpdated` instead of failing (`502`). |
| `MaxPageAttempts` | `3` | Re-fetches of a page whose *envelope* fails validation (not used for a wrong record count; see below). |

## Run
#### ![Bash](assets/bash-title.svg)
```bash
dotnet run --project src/InventoryAggregation.Api
curl -H "Authorization: Bearer <token>" http://localhost:5080/api/inventory/categories
```

### Endpoint

`GET /api/inventory/categories` (requires Bearer JWT authentication with the `InventoryRead` policy and is protected by rate limiting)

#### Optional Query Parameters

| Parameter | Type | Default | Notes |
|---|---|---|---|
| `category` | `string` | *(none)* | Filters results to a single category (trimmed, case-insensitive). |
| `minValue` | `decimal` | *(none)* | Filters categories to those with `totalInventoryValue >= minValue`. |
| `includeZero` | `bool` | `false` | When `true`, includes zero-quantity records in category items and counts instead of excluding them. |
| `sortBy` | `string` | `category` | Controls category ordering (`category` alphabetical, or `value` descending by `totalInventoryValue`). |

#### Example Response

```jsonc
{
  "categories": [
    {
      "category": "Electronics",
      "totalInventoryValue": 1799.88,
      "availableRecordCount": 1,
      "mostRecentlyUpdated": { "id": 1001, "name": "Thermal Receipt Printer", "lastUpdated": "2026-10-15T12:30:00Z" },
      "items": [ { "id": 1001, "name": "Thermal Receipt Printer", "price": 149.99, "quantity": 12, "lastUpdated": "2026-10-15T12:30:00Z" } ]
    }
  ],
  "summary": {                       // deliberate addition - see "Deviations"
    "generatedAt": "2026-11-20T18:00:00Z",
    "recordsRetrieved": 157, "duplicatesDiscarded": 0, "invalidRecordsExcluded": 0,
    "zeroQuantityRecordsExcluded": 12, "availableRecords": 145, "warnings": [],
    "isStale": false, "dataFetchedAt": "2026-11-20T17:58:00Z",
    "isComplete": true               // false when the records received differ from the total the upstream reported
  }
}
```

Failures return RFC 9457 `application/problem+json` with a generic message (details stay in the logs):

| Status | Meaning |
|---|---|
| 400 | Invalid query parameter value |
| 401 | Missing, expired, or invalid Bearer JWT |
| 403 | Authenticated caller lacks the required scope (`inventory.read` by default) |
| 429 | Rate limit exceeded (100 requests/minute per `sub` claim, client IP, or anonymous) |
| 503 | Upstream unreachable, returned 5xx/408/429 after retries, or the circuit breaker is open |
| 504 | Upstream did not answer within the time limits |
| 502 | Upstream answered with something unusable (4xx, malformed JSON, inconsistent pagination envelope, or conflicting duplicate records) |
| 500 | Anything unexpected (still a problem document, never a stack trace) |

## API documentation

When running in the Development environment, Swagger UI is available at `/swagger`, and the OpenAPI document is served at
`/swagger/v1/swagger.json`. The document describes `GET /api/inventory/categories`, its Bearer JWT security requirement (with an **Authorize** button in Swagger UI), its success and Problem Details responses, and the response fields. Swagger UI and the document are not served in other environments by default.

## Test
#### ![Bash](assets/bash-title.svg)
```bash
dotnet test                                   # whole solution (xunit.v3 on Microsoft Testing Platform)
dotnet run --project tests/InventoryAggregation.Tests    # alternative: the test project is itself an executable
```

### Coverage (100% gate)
#### ![Bash](assets/bash-title.svg)
```bash
pwsh ./scripts/coverage.ps1
```

Runs the suite with `Microsoft.Testing.Extensions.CodeCoverage`, measures only `InventoryAggregation.Api.dll`, prints any
uncovered lines, and exits non-zero if line or branch coverage is below 100%. (`coverlet.collector` does not work with
xunit.v3 4.x; the VSTest bridge was removed.) For an HTML report:
`dotnet tool install -g dotnet-reportgenerator-globaltool` then `reportgenerator -reports:TestResults/**/coverage.cobertura.xml -targetdir:coverage`.

### Benchmarks

The test project contains BenchmarkDotNet benchmarks (`Benchmarks/`):

* `AggregationBenchmarks` - sanitize / aggregate cost at 1,000 and 100,000 records, with allocations.
* `PagedFetchBenchmarks` - 40 pages at a simulated 2 ms each, concurrency 1 vs 4 vs 8.

Two always-on tests execute the benchmark methods once and assert correct results, so benchmark code cannot rot. The real
measurement run is opt-in because it is slow and only meaningful in Release:

#### ![Bash](assets/bash-title.svg)

```bash
INVENTORY_RUN_BENCHMARKS=true dotnet test -c Release --filter-method "*RunBenchmarkSuite"
```
#### ![PowerShell](assets/powershell-title.svg)
```powershell
$env:INVENTORY_RUN_BENCHMARKS="true"; dotnet test -c Release --filter-method "*RunBenchmarkSuite"
```

## Architecture note

```
HTTP GET --> Auth + RateLimiter + AuthZ --> InventoryEndpoints --> IInventoryReportService --> ReportCache (single-flight, TTL)
                                                                            |
                                                                            +--> IInventoryRecordSource  (PagedInventoryRecordSource: pagination + integrity checks)
                                                                            |        +--> IInventoryPageClient  (InventoryPageClient: the ONLY code that knows HTTP)
                                                                            |                 +--> HttpClient from IHttpClientFactory + standard resilience handler
                                                                            +--> RecordSanitizer  (validate/convert raw records)
                                                                            +--> IInventoryAggregator (pure grouping/totals/filtering)
```

* **`SecurityServiceCollectionExtensions`** - configures JWT Bearer authentication (`AuthOptions` validated at startup by `AuthOptionsValidator`), a deny-by-default fallback authorization policy, the `InventoryRead` scope policy (`scope` or `scp` claim), and per-caller fixed-window rate limiting (partitioned by `sub`, client IP, or `"anonymous"`).

* **`InventoryPageClient`** - one page per call; turns every HTTP/JSON outcome into a page or an `InventoryDataException`
  with a coarse failure kind. Typed client via `IHttpClientFactory`; redirects disabled so the API key cannot be forwarded.
* **Resilience pipeline** (`Microsoft.Extensions.Http.Resilience`, "standard handler", configured in `ServiceCollectionExtensions`):
  *retry* with exponential backoff + jitter for 5xx/408/429/transport errors/attempt timeouts (never for other 4xx);
  *attempt timeout* so one hung request cannot stall everything; *total timeout* bounding the whole call including retries;
  *circuit breaker* so a dead upstream fails fast instead of being hammered; a concurrency *rate limiter* guard. I use the library for
  these policies rather than hand-rolling them, but every number is configurable and covered by tests against the real pipeline.
* **`PagedInventoryRecordSource`** - walks the pages (bounded parallelism), validates each page's pagination envelope, and
  measures completeness against the total the upstream reported; see below.
  It depends only on `IInventoryPageClient`, so it is tested with an in-memory fake.
* **`RecordSanitizer` + `InventoryAggregator`** - pure functions over plain objects; they have no idea HTTP exists.
* **`ReportCache`** - the dataset is static, so the sanitized dataset (not the finished report) is cached, default 5 min, with
  single-flight rebuilds: concurrent callers share one upstream walk. A failed rebuild starts a `FailureRetryDelay` cooldown:
  callers get the last good dataset (when `MaxStale` allows) or fail fast with the same failure kind, instead of each retrying a
  failing upstream; requests queued behind a failing rebuild fail fast too. Cancellation is not a failure and starts no cooldown.
  Query filters and sorting are applied per request on top of the cached dataset.
* **Split rationale:** each seam is one reason to change - transport (client), pagination/integrity (source), business rules
  (sanitizer/aggregator), orchestration/caching (service), wire contract (`Contracts`, separate from the domain model).

### How completeness and page integrity are handled

1. **Structural & envelope integrity fails fast (502):** Every page must echo the requested page number, report a valid page
   size (`1..requestedPageSize`), satisfy `totalPages == ceil(totalRecords / pageSize)`, and keep `pageSize`, `totalPages`,
   and `totalRecords` consistent across every page in the walk. Transport errors, HTTP 5xx/429, and invalid JSON are retried
   by the resilience pipeline and fail with `502`/`503`/`504` if exhausted.
2. **Short pages are logged and surfaced rather than failing the walk:** Because the service needs to traverse every page
   to compute statistics across all available records (valid, invalid, duplicate, and zero-quantity), a page whose record
   count differs from the one its position implies (fewer *or* more) logs a warning (`LogUnexpectedPageSize`, Warning level)
   and is **not** re-fetched or rejected, rather than aborting the entire
   read. `PagedInventoryRecordSource` compares the collected record count (plus discarded duplicates) against
   `ReportedTotalRecords`; if the two differ, `RetrievedInventory.IsComplete` is `false` and
   `InventoryReportService` prepends an `"Incomplete dataset"` warning to `summary.warnings` and sets `summary.isComplete`
   to `false`, so callers never mistake a short read for a complete dataset. The figures are then computed from the records
   actually received.

## Assumptions and decisions

| Open question | Decision |
|---|---|
| Short pages (`records.Count` less than expected) | Logged as a warning and permitted to complete so all remaining pages can be traversed and counted; surfaced explicitly to callers via an `"Incomplete dataset"` entry in `summary.warnings`. Structural envelope mismatches, transport failures, and conflicting duplicate IDs still fail retrieval (`502`/`503`/`504`). |
| Duplicate ids | Identical repeats are dropped and counted (`summary.duplicatesDiscarded`). Same id with *different* content fails retrieval (502): we cannot know which is right. |
| Invalid records (missing field, negative price/quantity, blank name/category) | Excluded from all figures, counted in `summary.invalidRecordsExcluded` and described in `summary.warnings` (first 50). A structurally broken *page* (bad JSON, wrong types) fails the whole call. |
| Category matching | Trimmed and case-insensitive (`electronics` = `Electronics `); display name is the spelling used by the lowest-id record. |
| Money | `decimal` throughout; each category total rounded to 2 dp, half away from zero. |
| Most recently updated, ties | Newest `lastUpdated`; ties go to the lowest id (deterministic). |
| Timestamps | Converted to UTC and serialised with a `Z` suffix everywhere, including `summary.generatedAt` and `summary.dataFetchedAt`. |
| Ordering | Categories alphabetical (ignoring case) by default (or by `totalInventoryValue` descending when `sortBy=value`), items by id. |
| Zero-quantity records | Excluded by default before grouping so they affect no figure and empty categories are omitted (counted in `summary.zeroQuantityRecordsExcluded`); can be included on demand via `includeZero=true`. |
| Empty upstream dataset | Valid: `{"categories": []}`. |
| Page size | Requests 25 (the maximum) to minimise calls; honours a smaller size if the server insists. |
| API key header | Not specified in the brief; configurable (`ApiKeyHeaderName`, default `X-Api-Key`). |

### Deviations from the suggested response shape

* An extra top-level `summary` object, so exclusions, discarded duplicates, and dataset completeness warnings are visible to the caller instead of silent.
* Optional query parameters (`category`, `minValue`, `includeZero`, `sortBy`) and Bearer JWT authentication (`InventoryRead` policy) + rate limiting on the exposed endpoint.
* Failures use `application/problem+json` with 400/401/403/429/502/503/504 (a 200 with an empty list would hide an outage).

## Known limitations / what I would do next

* **Packages:** all versions live in `Directory.Packages.props` (central package management) and target the .NET 11 line
  (xunit.v3 **4.0.4**). Run `dotnet package list --outdated` to check for newer releases, and bump the xunit.v3 / Testing
  Platform / CodeCoverage packages **together**.
* Retries use exponential backoff with jitter and honour a `Retry-After` header when the upstream sends one.
* Resilience settings are read once at startup (changing them needs a restart); other settings use `IOptions`.
* The dataset cache is in-process and single-entry; with several instances each would walk the upstream. A distributed cache
  or conditional requests (ETag) would be next if the dataset were large or changing.
* After `CacheDuration` expires during an outage while `MaxStale` is active, the first failed rebuild (and one probe request each
  time `FailureRetryDelay` elapses) still waits up to `OverallTimeout` before falling back to the stale dataset, though requests
  during the `FailureRetryDelay` cooldown receive the stale dataset immediately. Serving stale data immediately and refreshing in
  the background would remove even the periodic probe wait.
* No background warm-up; the first request fills the cache.
* HTTPS redirection is not enabled in the app pipeline (HSTS is enabled outside Development; terminate TLS at the reverse proxy or configure HTTPS endpoints in production).
* Replace the placeholder `Authentication:Authority` in `appsettings.json` with your Identity Provider's URL before deploying.
* No health endpoint; no OpenTelemetry beyond what the resilience/HTTP libraries emit by default.
* A permanently inconsistent pagination envelope (e.g. totals that change between pages) yields a 502. A page whose *record count* is
  wrong does not: the report is built from what arrived and flagged with `summary.isComplete = false` and an "Incomplete dataset"
  warning. The flag is not cached separately from the data, so a stale report served after an upstream failure keeps its original
  completeness flag. A consumer that cannot tolerate partial figures must check `isComplete`.
* A `lastUpdated` without a UTC offset is outside the documented contract; `System.Text.Json` behaviour applies.
* Coverage is gated at 100% line/branch for the production assembly via `scripts/coverage.ps1`; compiler-generated async state
  machine branches can occasionally make the branch figure differ slightly between tool versions - the script prints exactly what is uncovered.
* **Latency bound:** retrieving the dataset is capped by `OverallTimeout` (default 30 s), which covers every page, HTTP retry and
  page re-fetch together; exceeding it returns `504`. Without that cap the worst case would be roughly
  pages × `MaxPageAttempts` × HTTP attempts × attempt timeout. After a failed rebuild, `FailureRetryDelay` (default 30 s) keeps
  later requests from waiting on the upstream again: they receive the stale dataset or fail fast with the same status, so at most
  one request per delay window pays the up-to-`OverallTimeout` probe. Serving stale data immediately and refreshing in the
  background would remove that probe wait too.
