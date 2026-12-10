# Day 4 Task 2 — Quotes API Test Coverage

The Day 3 Quotes API reached **99.32% line coverage**, exceeding the 80% target. All **175 tests passed** across three suites.

## Coverage results

| Test suite | Tests passed | Lines covered | Cobertura report |
|---|---:|---:|---|
| `Quotes.Tests.Unit` | 65 | 173 / 1,476 | [Unit report](coverage/unit.cobertura.xml) |
| `QuotesApi.Tests` | 37 | 1,299 / 1,476 | [API report](coverage/api.cobertura.xml) |
| `Quotes.Tests.Integration` | 73 | 1,426 / 1,476 | [Integration report](coverage/integration.cobertura.xml) |
| **Combined** | **175** | **1,466 / 1,476 (99.32%)** | |

The combined line total counts each source line once if any suite covered it. The branch audit found **147 of 152 outcomes covered (96.71%)** by comparing the reports with the source and tests where Cobertura only recorded partial coverage.

## What changed

- Added tests for the `create-user` command, including email and password boundaries, first-time account creation, and password resets.
- Added `WebApplicationFactory` tests for authorization, invalid auth configuration, pagination boundaries, and missing collections.
- Verified that a refresh token is rejected after its user is deleted and that the request consumes no token and issues no replacement.
- Tested rolling back and reapplying the SQLite migrations.
- Removed the unused `DeleteAsync` method from the collection repository and its interface.

Ten lines remain uncovered. They are in the terminal-specific password input code and the collection-not-found handler for a collection disappearing after the initial lookup.

## Run the tests

From `DAY4/QuotesAPI/80cov`:

```powershell
dotnet test .\Quotes.Tests.Unit\Quotes.Tests.Unit.csproj --collect:"XPlat Code Coverage"
dotnet test .\QuotesApi.Tests\QuotesApi.Tests.csproj --collect:"XPlat Code Coverage"
dotnet test .\Quotes.Tests.Integration\Quotes.Tests.Integration.csproj --collect:"XPlat Code Coverage"
```

Each command writes a new `coverage.cobertura.xml` under its test project's `TestResults` directory. The reports linked above are from the final local run.

## Reflection

The uncovered branch that surprised me most was the existing-user path in `create-user`. The original HTTP tests seeded accounts directly, so login could pass even if the CLI password-reset flow broke. The new integration test exercises the reset and checks that the old password stops working, the new password works, and the original account is updated in place. I learned that successful login tests can leave the code that creates and changes credentials untested.
