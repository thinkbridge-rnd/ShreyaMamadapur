# Quotes API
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
