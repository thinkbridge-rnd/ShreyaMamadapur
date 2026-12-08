# Quotes API

A .NET 10 minimal API that stores quotes in SQLite using EF Core. The app
applies pending database migrations at startup.

- **Day 1:** quote endpoints and the `Collection` aggregate.
- **Day 2, Task 4:** a rich `Quote` model with a factory method, fixed text,
  and soft deletion (see [Rich Quote model](#day-2-task-4-rich-quote-model)).

## Run locally

From the folder containing `QuotesApi.csproj`:

```powershell
dotnet run
```

Leave the app running and open a second window for the commands below.

## Test the quote endpoints in Command Prompt

Open a **Command Prompt** window and set the base URL:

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

Run the fetch command again to confirm it returns `404 Not Found`. The quote
is soft-deleted: its row stays in the database, but the API no longer returns
it.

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

## Day 2, Task 4: Rich Quote model

For the reasons behind this design, see [WHY.md](WHY.md).

### Creating a quote

`Quote.Create(author, text)` is the only way to make a new quote. It trims
both values, then checks them:

- the author must be 1–200 characters;
- the text must be 1–1,000 characters.

If both values are valid, it returns the new quote. If not, it returns
domain errors instead of a quote, one for each field that failed.

`POST /api/quotes` calls `Quote.Create`. Domain errors become the same
`400 Bad Request` validation response as before, with errors under `author`
and `text`:

- **Blank values:** "Author is required." and "Quote text is required."
- **Values that are too long:** "Author must be at most 200 characters." and
  "Quote text must be at most 1000 characters."

### Quote text stays fixed

`Quote` has no public setters and no method that changes the text. Once a
quote is created, its text can't be edited. Code outside the class can't skip
the rules, either: it can't build a quote except through `Quote.Create`.

### Soft deletion

`DELETE /api/quotes/{id}` calls `quote.Delete()`, which marks the quote as
deleted. The row stays in the database.

Normal reads leave deleted quotes out, using an EF Core query filter in
`QuotesDbContext`:

- `GET /api/quotes` doesn't list them;
- `GET /api/quotes/{id}` returns `404 Not Found`;
- deleting the same quote again returns `404 Not Found`;
- a deleted quote can't be added to a collection (`404 Not Found`).

The deleted flag isn't part of the JSON response, so the response shape hasn't
changed.

### Migration for existing quotes

The `AddQuoteSoftDelete` migration adds an `IsDeleted` column to the `Quotes`
table. Existing rows get `false`, so every quote that was already there stays
visible. The app applies the migration automatically the next time it starts;
there's nothing to run by hand.

## Run the tests

From the folder containing `QuotesApi.csproj`:

```cmd
dotnet test QuotesApi.Tests
```

Result from the previous run:

```text
Passed!  - Failed:     0, Passed:    12, Skipped:     0, Total:    12, Duration: 3 s - QuotesApi.Tests.dll (net10.0)
```

The tests cover:

- `Quote.Create`: trimming, the 200 and 1,000 character limits, blank values,
  and the soft-delete flag;
- the API: validation errors, soft deletion keeping the row while hiding the
  quote, and deleted quotes not being addable to a collection;
- the migration: a database created before this change still loads its
  quotes;
- an existing collection test.

Each test uses its own temporary database, so your local `quotes.db` isn't
changed.
