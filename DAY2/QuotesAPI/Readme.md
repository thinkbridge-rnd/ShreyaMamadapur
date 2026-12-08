# Quotes API

A .NET 10 minimal API that stores quotes in SQLite using EF Core. The app
applies pending database migrations at startup.

- **Day 1:** quote endpoints and the `Collection` aggregate.
- **Day 2:** dependency injection with an injectable `IClock`, service
  lifetimes, and a test that uses a fake clock
  (see [Day 2](#day-2-dependency-injection-and-a-testable-clock)).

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

Creating and deleting quotes needs an access token in `TOKEN`. Follow
[Day 2: JWT authentication](#day-2-jwt-authentication) to sign in first.

### 1. Create a quote — 200 OK

```cmd
curl.exe -i -X POST "%BASE_URL%/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer %TOKEN%" -d "{\"author\":\"Shreya\",\"text\":\"Start small.\"}"
```

The response body is the new quote, and the `Location` header points to it.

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
curl.exe -i -X DELETE "%BASE_URL%/api/quotes/%QUOTE_ID%" -H "Authorization: Bearer %TOKEN%"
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
Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1
```

The test uses its own temporary database and deletes it afterwards, so your
local `quotes.db` isn't changed.

## Day 2: JWT authentication

Creating and deleting quotes now needs a signed-in user. Reading quotes is
still public.

| Endpoint | Token required? |
| --- | --- |
| `GET /api/quotes`, `GET /api/quotes/{id}` | No |
| `POST /api/quotes`, `DELETE /api/quotes/{id}` | Yes |
| `POST /api/auth/login` | No |

### 1. Set the signing key (once per machine)

Tokens are signed with HS256 using a 256-bit key. The key is never committed:
`appsettings.json` holds only the issuer and audience. For local development,
store the key with .NET user secrets, which live in your user profile, outside
the repository. In PowerShell, from the folder containing `QuotesApi.csproj`:

```powershell
$bytes = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($bytes))
```

Outside Development, set the `Jwt__SigningKey` environment variable instead.
The app refuses to start if the key is missing or shorter than 32 bytes.

### 2. Create a local test user

```cmd
dotnet run -- create-user you@example.com
```

The command asks for a password (at least 12 characters) without showing it,
stores only its BCrypt hash in the `Users` table, and exits. Run it again with
the same email to reset the password. The password is never passed on the
command line, so it doesn't end up in your shell history.

### 3. Sign in and call a protected endpoint

Start the API with `dotnet run`, then in Command Prompt:

```cmd
curl.exe -i -X POST "%BASE_URL%/api/auth/login" -H "Content-Type: application/json" -d "{\"email\":\"you@example.com\",\"password\":\"<your password>\"}"
```

This command does include the password, so use a local test password only. A
successful login returns `200 OK`:

```json
{"access_token":"<redacted>","refresh_token":"<redacted>","expires_in":900}
```

Copy the `access_token` value, then:

```cmd
set /p "TOKEN=Paste the access token: "
curl.exe -i -X POST "%BASE_URL%/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer %TOKEN%" -d "{\"author\":\"Shreya\",\"text\":\"Start small.\"}"
```

| Request | Result |
| --- | --- |
| No `Authorization` header | `401 Unauthorized`, `WWW-Authenticate: Bearer` |
| Valid token | `200 OK` with the new quote and a `Location` header |
| Expired token | `401 Unauthorized`, `WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired at '...'"` |

The access token lasts 15 minutes, with no grace period. The API checks its
signature, issuer, audience and expiry.

The `refresh_token` is a random value that the server doesn't store, and
there is no refresh endpoint yet. In this exercise it can't be used for
anything; when it expires, sign in again.
