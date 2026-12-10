## Day 3 Task 6 — Integration Testing with WebApplicationFactory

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
