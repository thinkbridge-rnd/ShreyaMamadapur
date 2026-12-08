# Quotes API

A .NET 10 minimal API that stores quotes in SQLite using EF Core. The app
applies pending database migrations at startup.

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