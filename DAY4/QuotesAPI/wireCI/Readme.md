## Day 4 Task 1: Wire CI with GitHub Actions

This folder is a copy of the Day 3 Task 7 project
(`DAY3/QuotesAPI/testcontainers-mssql`). It holds the API, its SQLite and SQL
Server migrations, and all four test projects. `QuotesApi.sln` includes every
project, so one `dotnet test` runs all four suites, including the SQL Server
suite.

The workflow is [`.github/workflows/ci.yml`](../../../.github/workflows/ci.yml)
at the repository root. Its job, **`QuotesAPI build, tests and coverage`**, is
the status check that the `main` ruleset requires.

| Setting | Value |
| --- | --- |
| Triggers | A push to any branch, and a pull request to `main` |
| Runner | `ubuntu-24.04`, which has Docker preinstalled for Testcontainers |
| SDK | .NET 10 (`10.0.x`) |
| Steps | `dotnet restore`, `dotnet build --no-restore`, then `dotnet test --no-build --logger "trx;LogFileName=test-results.trx" --collect:"XPlat Code Coverage"` |
| SQL Server | No service container. The xUnit fixture starts `mcr.microsoft.com/mssql/server:2022-CU27-ubuntu-22.04` with Testcontainers. The workflow checks Docker first. |
| Artifact | `quotesapi-test-results-and-coverage`: each test project's TRX and Cobertura reports. It is uploaded even when tests fail. |

**When CI fails.** The job fails if:

- any test fails;
- any of the four test projects is missing its TRX or Cobertura report;
- any project ran no tests, or left tests not executed (this proves the SQL
  Server suite really ran);
- combined line coverage is below 70%.

Combined coverage counts each source line once across all suites: a line
counts as covered if any suite runs it. The job summary shows a table of
results for each project and the combined coverage.

Run the same steps locally from this folder. The SQL Server suite needs a
running Docker engine.

```powershell
dotnet restore
dotnet build --no-restore
dotnet test --no-build --logger "trx;LogFileName=test-results.trx" --collect:"XPlat Code Coverage"
```

---

## Day 3 Task 7: SQL Server Integration Tests with Testcontainers

`Quotes.Tests.SqlServer` runs the real API against **SQL Server 2022 in Docker**.
Testcontainers starts the container. The Task 6 SQLite suite still runs
unchanged, as do the unit tests and the `QuotesApi.Tests` suite.

**GitHub link:** _pending, to be added after the push._

### Files changed

| File | Change |
| --- | --- |
| [QuotesApi.csproj](QuotesApi.csproj) | Edited: excludes the new `Quotes.Tests.SqlServer` and `SqlServerMigrations` folders from the API build. No package or code changes to the API. |
| [SqlServerMigrations/QuotesApi.SqlServerMigrations.csproj](SqlServerMigrations/QuotesApi.SqlServerMigrations.csproj) | New: a separate project for the SQL Server migration set. It references `Microsoft.EntityFrameworkCore.SqlServer` 10.0.11, the same version as the API's SQLite provider. |
| [SqlServerMigrations/SqlServerMigrationsAssembly.cs](SqlServerMigrations/SqlServerMigrationsAssembly.cs) | New: provides the assembly name that the test host passes to `MigrationsAssembly(...)`, plus a design-time factory for `dotnet ef`. |
| [SqlServerMigrations/Migrations/](SqlServerMigrations/Migrations/) | New: the `SqlServerInitialCreate` migration and its snapshot, generated from the current model. Columns use `datetimeoffset`, `uniqueidentifier`, `nvarchar(n)` and identity types. |
| [Quotes.Tests.SqlServer/Quotes.Tests.SqlServer.csproj](Quotes.Tests.SqlServer/Quotes.Tests.SqlServer.csproj) | New: the xUnit project. It references `Testcontainers.MsSql` 4.17.0 and the SQL Server provider 10.0.11, and links the Task 6 `FakeClock` and `ResponseAssertions` files instead of copying them. |
| [Infrastructure/SqlServerContainerFixture.cs](Quotes.Tests.SqlServer/Infrastructure/SqlServerContainerFixture.cs) | New: starts one SQL Server 2022 container for the whole suite and stops it afterward. Gives each test its own database name. |
| [Infrastructure/SqlServerQuotesApiFactory.cs](Quotes.Tests.SqlServer/Infrastructure/SqlServerQuotesApiFactory.cs) | New: a `WebApplicationFactory<Program>` that configures `UseSqlServer`, selects the SQL Server migrations and installs the fake clock. It drops its database on dispose. |
| [SqlServerDatabaseSetupTests.cs](Quotes.Tests.SqlServer/SqlServerDatabaseSetupTests.cs) | New: checks the provider, the applied migrations and per-test database isolation. |
| [SqlServerApiTests.cs](Quotes.Tests.SqlServer/SqlServerApiTests.cs) | New: covers a write/read through the API, a `datetimeoffset` round trip, and refresh-token rotation, replay and concurrent redemption. |
| `.github/workflows/day3-testcontainers-mssql.yml` (repository root) | New: runs the SQL Server suite on `ubuntu-24.04`. |
| [Readme.md](Readme.md) | Edited: adds this section. |

Not changed: `Program.cs`, `QuotesDbContext`, the SQLite `Migrations/` folder
(still identical to the Task 6 copy), the Task 6 `QuotesApiFactory`, and every
existing test.

### How the SQL Server test host works

- **One container per suite.** `SqlServerContainerFixture` is an xUnit
  collection fixture (`IAsyncLifetime`). It builds
  `mcr.microsoft.com/mssql/server:2022-CU27-ubuntu-22.04`. The tag is pinned, so
  local and CI runs use the same SQL Server build. Every SQL Server test class
  uses `[Collection("SQL Server")]`, so they share this one container. The
  connection string comes from `container.GetConnectionString()`.
- **One database, factory and client per test.** Each test creates its own
  `SqlServerQuotesApiFactory`. The factory sets `Initial Catalog` to a new
  `quotes_test_<guid>` name, and each test creates its own `HttpClient`. Each
  test seeds only the rows it needs. Disposing the factory stops the host and
  drops that database.
- **A separate SQL Server migration set.** The API's `Migrations/` were
  generated for SQLite (`TEXT`, `INTEGER`), so they are not reused. EF Core
  reads migrations only from the configured migrations assembly. The test
  host uses
  `UseSqlServer(cs, sql => sql.MigrationsAssembly("QuotesApi.SqlServerMigrations"))`,
  so it sees only `SqlServerInitialCreate`. The SQLite history is unchanged.
- **Normal startup applies the migrations.** `Program.cs` still calls
  `MigrateAsync()`, which creates the per-test database and applies the SQL
  Server migration. `EnsureCreated` is not used.
- **The real pipeline and the Task 6 fake clock.** Only `QuotesDbContext` and
  `IClock` are replaced. Authentication, authorization policies, endpoints,
  repositories and `RefreshTokenService` are the app's own code.

### What the SQL Server suite covers

| Test | What it proves |
| --- | --- |
| `Startup_NewDatabase_UsesSqlServerProviderAndAppliesSqlServerMigrations` | The provider is `Microsoft.EntityFrameworkCore.SqlServer`, and `@@VERSION` reports SQL Server 2022. `DB_NAME()` is this test's database. `__EFMigrationsHistory` contains only `SqlServerInitialCreate`, with no pending migrations. The columns are `datetimeoffset`, `uniqueidentifier` and `nvarchar`, not SQLite `TEXT`. |
| `NewFactory_SameContainer_GetsItsOwnEmptyDatabase` | A second factory uses the same server with a different database and sees none of the first factory's rows. |
| `CreateQuote_ThenReadIt_RoundTripsThroughSqlServer` | Login, `POST /api/quotes`, `GET /api/quotes/{id}` and `GET /api/quotes` all work against SQL Server. Unicode (Tamil) text survives the `nvarchar` columns, and `OwnerId` is saved. |
| `AddCollectionItem_SubSecondTimeWithOffset_RoundTripsExactlyThroughDatetimeoffset` | A fake-clock time at `+05:30` with seven fractional digits keeps every tick and its offset, both in the response and when read back from `datetimeoffset(7)`. |
| `Refresh_RotateThenReplayOldToken_RevokesWholeFamilyInSqlServer` | Rotating A to B runs in a SQL Server transaction. Replaying A returns 401 and revokes the whole family, so B also returns 401. The stored `UsedAt`, `RevokedAt` and `ExpiresAt` match the fake clock. |
| `Refresh_SameTokenTwiceConcurrently_OnlyOneRotationSucceedsAndFamilyIsRevoked` | Two concurrent refreshes with the same token: SQL Server's row lock on the conditional `UPDATE ... WHERE UsedAt IS NULL` lets only one succeed. The other request returns 401 and revokes the family, including the winner's replacement token. |

### Run the suite locally

Docker must be running (Docker Desktop, or any Docker engine that
Testcontainers can reach). From the folder that contains `QuotesApi.csproj`:

```powershell
dotnet test Quotes.Tests.SqlServer/Quotes.Tests.SqlServer.csproj
```

The first run downloads the SQL Server image (about 1.5 GB). The other suites
do not need Docker:

```powershell
dotnet test Quotes.Tests.Integration/Quotes.Tests.Integration.csproj   # SQLite, Task 6
dotnet test Quotes.Tests.Unit/Quotes.Tests.Unit.csproj
dotnet test QuotesApi.Tests/QuotesApi.Tests.csproj
```

To regenerate the SQL Server migration after a model change:

```powershell
dotnet ef migrations add <Name> --project SqlServerMigrations --startup-project SqlServerMigrations --output-dir Migrations
```

### CI (GitHub Actions)

The workflow is `.github/workflows/day3-testcontainers-mssql.yml` at the
repository root. It runs on pull requests to `main` that touch this folder,
and it can also be started manually.

```yaml
jobs:
  sql-server-integration-tests:
    runs-on: ubuntu-24.04
    timeout-minutes: 20
    defaults:
      run:
        working-directory: DAY3/QuotesAPI/testcontainers-mssql
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'
      # The xUnit fixture starts the SQL Server 2022 container itself.
      - run: dotnet test Quotes.Tests.SqlServer/Quotes.Tests.SqlServer.csproj --configuration Release
```

### Verification results (2026-12-09, Windows 11, .NET SDK 10.0.404)

| Check | Result |
| --- | --- |
| Build of `Quotes.Tests.SqlServer` (API, migrations and tests) | Succeeded with 0 errors and no compiler or NuGet warnings. |
| `dotnet ef migrations has-pending-model-changes` (SQL Server set) | "No changes have been made to the model since the last migration." |
| `dotnet ef migrations script --idempotent` (SQL Server set) | Generated: 6 `CREATE TABLE` statements (5 tables plus `__EFMigrationsHistory`). |
| `Quotes.Tests.Integration` (SQLite, Task 6) | **42 passed**, 0 failed, 0 skipped |
| `Quotes.Tests.Unit` | **60 passed**, 0 failed, 0 skipped |
| `QuotesApi.Tests` | **36 passed**, 0 failed, 0 skipped |
| `Quotes.Tests.SqlServer` (6 tests) | **Pending: Docker is not available on this machine.** |
| GitHub Actions run | **Pending: not pushed yet.** |

**Docker blocker.** This machine has no Docker engine: the `docker` CLI is not
installed, Docker Desktop is not installed, and WSL is not installed. All 6
SQL Server tests were discovered and compiled. Each one failed in the fixture
before any test code ran, with this error:

```
DotNet.Testcontainers.Builders.DockerUnavailableException : Docker is either not running or misconfigured. Please ensure that Docker is running and that the endpoint is properly configured.
-------- DotNet.Testcontainers.Builders.DockerUnavailableException : Failed to connect to Docker endpoint at 'npipe://./pipe/docker_engine'.
Failed!  - Failed:     6, Passed:     0, Skipped:     0, Total:     6, Duration: 61 ms - Quotes.Tests.SqlServer.dll (net10.0)
```

The SQL Server run is first expected to complete in GitHub Actions, or locally
once Docker is installed.

**Dependency note.** `Microsoft.Data.SqlClient` brings in
`System.Security.Cryptography.Pkcs` 9.0.11, which has known vulnerabilities
(NU1902 and NU1903). Both new projects pin it to 10.0.16.

---

## Day 3 Task 6 (previous): Integration Testing with WebApplicationFactory

`Quotes.Tests.Integration` runs the real API in memory with
`WebApplicationFactory<Program>` and sends HTTP requests through the full
pipeline: routing, the JWT bearer handlers, authorization policies, endpoint
handlers, repositories and EF Core. The Task 5 unit tests and the earlier
`QuotesApi.Tests` suite are unchanged.

### Files changed

| File | Change |
| --- | --- |
| [QuotesApi.csproj](QuotesApi.csproj) | Edited: excludes `Quotes.Tests.Integration` files from the API build. |
| [Readme.md](Readme.md) | Edited: documents the Task 6 setup, coverage and results. |
| [Quotes.Tests.Integration.csproj](Quotes.Tests.Integration/Quotes.Tests.Integration.csproj) | New: configures the xUnit integration test project. |
| [Infrastructure/QuotesApiFactory.cs](Quotes.Tests.Integration/Infrastructure/QuotesApiFactory.cs) | New: runs the real app with a fresh in-memory SQLite database per test. Startup applies the real EF migrations. |
| [Infrastructure/FakeClock.cs](Quotes.Tests.Integration/Infrastructure/FakeClock.cs) | New: gives tests control over the application clock. |
| [Infrastructure/ResponseAssertions.cs](Quotes.Tests.Integration/Infrastructure/ResponseAssertions.cs) | New: checks ProblemDetails responses. |
| [AuthEndpointTests.cs](Quotes.Tests.Integration/AuthEndpointTests.cs), [MeEndpointTests.cs](Quotes.Tests.Integration/MeEndpointTests.cs), [QuoteEndpointTests.cs](Quotes.Tests.Integration/QuoteEndpointTests.cs), [CollectionEndpointTests.cs](Quotes.Tests.Integration/CollectionEndpointTests.cs) | New: exercise the API routes through `HttpClient`. |
| [DatabaseSetupTests.cs](Quotes.Tests.Integration/DatabaseSetupTests.cs) | New: checks that migrations are applied, request scopes see the same test database, and each new factory starts with an empty database. |

### Run the tests

From the folder that contains `QuotesApi.csproj`:

```powershell
dotnet test Quotes.Tests.Integration/Quotes.Tests.Integration.csproj
```

Latest local run: **42 passed, 0 failed, 0 skipped, in 7 s.**

```
Passed!  - Failed:     0, Passed:    42, Skipped:     0, Total:    42, Duration: 7 s - Quotes.Tests.Integration.dll (net10.0)
```

### How the test host works

The factory replaces only two services, the database and the clock:

- **Database.** The app's `Data Source=quotes.db` registration is removed.
  `QuotesDbContext` uses an in-memory SQLite database on one `SqliteConnection`.
  The factory opens it when the factory is created and closes it on dispose.
  Every request scope shares that connection, so seeded data is visible to the
  next request. Each test creates its own factory, so it starts with an empty
  database, and the real `quotes.db` is never touched.
- **Migrations.** `Program.cs` still calls `MigrateAsync()` at startup, so the
  six real EF migrations build the schema (`EnsureCreated` is not used).
- **Clock.** `IClock` is replaced by `FakeClock`. It starts at the current
  time, rounded down to the second, and moves only when a test calls
  `Advance`, so timestamps can be checked for exact values. It does not use a
  fixed past date, because the real JWT handler checks token lifetimes against
  the real time.
- **Auth.** Nothing in the auth pipeline is replaced. The factory sets a random
  `Jwt:SigningKey` and test Entra IDs. Tests send real bearer tokens: tokens
  from `POST /api/auth/login`, internal tokens signed with the app's key, and
  Entra-shaped tokens signed by a test RSA key. That key is supplied as fixed
  OpenID Connect metadata, so no real tenant is contacted.

Each test seeds only the rows it needs (`SeedUserAsync`, `SeedQuoteAsync`,
`SeedCollectionAsync`) and reads the database back through a new scope
(`QueryAsync`).

### Coverage

| Route | Auth | Tests cover |
| --- | --- | --- |
| `POST /api/auth/login` | anonymous | 200 with tokens, 400 validation ProblemDetails, 401 wrong password |
| `POST /api/auth/refresh` | anonymous | 200 rotation, 400 validation ProblemDetails, 401 on replay (family revoked), 401 after clock reaches expiry |
| `GET /api/me` | Entra + `access_as_user` | 200, 401 no token, 403 missing scope, 403 internal token |
| `GET /api/quotes` | public | 200 paging, 400 validation ProblemDetails |
| `GET /api/quotes/{id}` | public | 200, 404 |
| `POST /api/quotes` | internal + `quotes.write` | 200 with login token, 400 validation ProblemDetails, 400 malformed JSON, 401 no token, 401 expired token, 403 no scope |
| `DELETE /api/quotes/{id}` | internal + owner | 204, 403 other user, 401 no token, 404 |
| `POST /api/collections` | internal + `quotes.write` | 201, 400 rule ProblemDetails, 401, 403 |
| `POST /api/collections/{id}/items` | internal + `quotes.write` + owner | 200 with fake-clock `AddedAt`, 404 quote ProblemDetails, 400 duplicate ProblemDetails, 404 collection, 401, 403 scope, 403 other user |
| `DELETE /api/collections/{id}/items/{quoteId}` | internal + `quotes.write` + owner | 204, 404, 401, 403 scope, 403 other user |

Three more tests check the setup itself: all migrations are applied, separate
scopes read the same database, and a new factory starts empty.

**Validation errors and malformed JSON return different 400 responses:**

- **Validation errors** come from the endpoint handlers, for example a blank
  author or `page=0`. They return `400` with an
  `application/problem+json` ProblemDetails body that lists the invalid fields.
- **Malformed JSON**, such as `{ "author": `, is rejected before the handler
  runs. It currently returns `400` with an empty body, not ProblemDetails.
  The test records this current behavior.

### Exercise examples

- WebApplicationFactory subclass:
  [QuotesApiFactory](Quotes.Tests.Integration/Infrastructure/QuotesApiFactory.cs#L29)
- Happy path:
  [CreateQuote_LoginTokenWithWriteScope_Returns200AndSavesOwner](Quotes.Tests.Integration/QuoteEndpointTests.cs#L72)
- Error path:
  [CreateQuote_BlankAuthorAndMissingText_Returns400ValidationProblem](Quotes.Tests.Integration/QuoteEndpointTests.cs#L98)
