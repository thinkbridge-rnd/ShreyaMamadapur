# Quotes API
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
