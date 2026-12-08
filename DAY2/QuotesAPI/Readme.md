# Quotes API

A .NET 10 minimal API that stores quotes in SQLite using EF Core. The app
applies pending database migrations at startup.

- **Day 1:** quote endpoints and the `Collection` aggregate.
- **Day 2:** dependency injection with an injectable `IClock`, service
  lifetimes, and a test that uses a fake clock
  (see [Day 2](#day-2-dependency-injection-and-a-testable-clock)).
- **Day 2, Task 2:** request cancellation flows from the collection endpoints
  down to EF Core (see [Cancellation](#day-2-task-2-request-cancellation)).

## Run locally

From the folder containing `QuotesApi.csproj`:

```powershell
dotnet run
```

Leave the app running. Open a second PowerShell window for the tests below.
If the app prints a different port, update `$baseUrl`.

## Test the four endpoints in Command Prompt

Run `dotnet run` from the folder containing `QuotesApi.csproj`. Leave it
running and open a second **Command Prompt** window for the commands below.

```cmd
set "BASE_URL=http://localhost:5250"
```

If your API prints a different port, update `BASE_URL` to match.

### 1. Create a quote — 201 Created

```cmd
curl.exe -i -X POST "%BASE_URL%/api/quotes" -H "Content-Type: application/json" -d "{\"author\":\"Shreya\",\"text\":\"Start small.\"}"
```

Copy the `id` from the response. Run the next command, type that ID, and press Enter.

```cmd
set /p "QUOTE_ID=Enter the new quote ID: "
```

### 2. List quotes with pagination — 200 OK

```cmd
curl.exe -i "%BASE_URL%/api/quotes?page=1&size=10"
```

### 3. Fetch the quote you just created — 200 OK

```cmd
curl.exe -i "%BASE_URL%/api/quotes/%QUOTE_ID%"
```

### 4. Delete that quote — 204 No Content

```cmd
curl.exe -i -X DELETE "%BASE_URL%/api/quotes/%QUOTE_ID%"
```

Run the fetch command again to confirm it returns `404 Not Found`.

## Test the collection endpoints in Command Prompt

A collection is an aggregate: all item changes go through `Collection`, which
enforces its rules (name 3–80 characters after trimming, at most 50 quotes, no
duplicate quotes). Rule violations return `400 Bad Request` with an
`application/problem+json` ProblemDetails body.

Use the same `BASE_URL` as above. Create a quote first (step 1 above) and set
`QUOTE_ID` to its ID; don't delete it before running these commands.

### 1. Create a collection — 201 Created

```cmd
curl.exe -i -X POST "%BASE_URL%/api/collections" -H "Content-Type: application/json" -d "{\"name\":\"My favorites\",\"ownerId\":\"shreya\"}"
```

Copy the `id` from the response. Run the next command, type that ID, and press Enter.

```cmd
set /p "COLLECTION_ID=Enter the new collection ID: "
```

### 2. Add the quote to the collection — 200 OK

```cmd
curl.exe -i -X POST "%BASE_URL%/api/collections/%COLLECTION_ID%/items" -H "Content-Type: application/json" -d "{\"quoteId\":%QUOTE_ID%}"
```

### 3. Add the same quote again — 400 Bad Request (ProblemDetails)

```cmd
curl.exe -i -X POST "%BASE_URL%/api/collections/%COLLECTION_ID%/items" -H "Content-Type: application/json" -d "{\"quoteId\":%QUOTE_ID%}"
```

Expected response (the `traceId` will differ):

```text
HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"Collection rule violated","status":400,"detail":"Quote 1 is already in this collection.","traceId":"..."}
```

### 4. Remove the quote from the collection — 204 No Content

```cmd
curl.exe -i -X DELETE "%BASE_URL%/api/collections/%COLLECTION_ID%/items/%QUOTE_ID%"
```

Run the remove command again to confirm it returns `404 Not Found`.

## Day 2: Dependency injection and a testable clock

### `IClock` instead of reading the system time directly

Code that calls `DateTimeOffset.UtcNow` directly can't be tested with a known
time. The API now reads the current time through an injected clock:

- `Services/IClock.cs` — the interface (`DateTimeOffset UtcNow { get; }`).
- `Services/SystemClock.cs` — the production clock; returns `DateTimeOffset.UtcNow`.
- `Services/CollectionItemService.cs` — handles "add a quote to a collection".
  It receives `ICollectionRepository`, `IQuoteRepository` and `IClock` through
  its constructor and calls `collection.AddItem(quoteId, clock.UtcNow)`.

`Collection` is an EF Core entity, so DI doesn't create it and can't inject
into it. Instead, `Collection.AddItem(quoteId, addedAt)` receives the time from
the service. The aggregate rules (name length, 50-item limit, no duplicates)
still live in `Collection`, and the HTTP responses are unchanged.

### Service lifetimes

All registrations are in `Extensions/InfrastructureExtensions.cs`.

| Lifetime | Registration | Why |
| --- | --- | --- |
| Singleton | `IClock` → `SystemClock` | Holds no state and is safe to share, so one instance serves the whole app. |
| Scoped | `QuotesDbContext`, `IQuoteRepository`, `ICollectionRepository` | The DbContext tracks the entities loaded during one request, so each HTTP request gets its own; the repositories share it. |
| Transient | `CollectionItemService` | Holds no state and is cheap to create, so a new instance each time is fine. It only runs inside a request, so it can use the scoped repositories. |

### How the clock is supplied

- **Production:** when `POST /api/collections/{id}/items` runs, ASP.NET Core
  creates `CollectionItemService` and passes the shared `SystemClock` into its
  constructor.
- **Tests:** `QuotesApi.Tests/CollectionClockTests.cs` starts the real API with
  `WebApplicationFactory<Program>`. `ConfigureTestServices` replaces `IClock`
  with a `FakeClock` that always returns `2026-01-15T09:30:00Z` and points EF
  Core at a temporary SQLite file. The test creates a quote and a collection,
  adds the quote, and checks that `addedAt` equals the fixed time, both in
  the API response and in the database.

### Run the test

From the folder containing `QuotesApi.csproj`:

```cmd
dotnet test QuotesApi.Tests
```

Expected result:

```text
Passed!  - Failed:     0, Passed:     2, Skipped:     0, Total:     2
```

The test uses its own temporary database and deletes it afterwards, so your
local `quotes.db` isn't changed.

## Day 2, Task 2: Request cancellation

Each collection endpoint receives the request's `CancellationToken` (ASP.NET
Core binds it to `HttpContext.RequestAborted`) and passes it to every async
call beneath it:

```text
CollectionEndpoints  ->  CollectionItemService.AddItemAsync
                     ->  ICollectionRepository / IQuoteRepository
                     ->  EF Core: SingleOrDefaultAsync, SaveChangesAsync
```

If the client disconnects, EF Core cancels the database command and throws
`OperationCanceledException`. `app.UseExceptionHandler()` recognises an
exception caused by an aborted request: it logs it at debug level instead of
as an error, and sets the status to `499 Client Closed Request` instead of 500.

`QuotesApi.Tests/CollectionCancellationTests.cs` checks this against the real
endpoint. An EF Core command interceptor holds the `INSERT INTO
"CollectionItems"` open until its token is cancelled. The test sends
`POST /api/collections/{id}/items`, waits until the request reaches that
INSERT, then cancels the client request. It then checks that:

1. the client call throws `OperationCanceledException`;
2. the token reached the EF Core command, so the INSERT was cancelled instead
   of running to completion;
3. the server finished the request with status 499;
4. the database has no item for the collection.

If the token is dropped anywhere on the save path (the endpoint, the service,
`UpdateAsync` or `SaveChangesAsync`), check 2 fails.
