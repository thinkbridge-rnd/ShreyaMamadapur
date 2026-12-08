# Quotes API

## Day 2, Task 3: Testing the domain layer

`Tests.Domain` is a separate test project that checks the `Collection` rules
on their own. It uses xUnit to run the tests and Fluent Assertions to write
the checks. Each test creates a new `Collection` and calls its public methods
directly. It doesn't start the API or use a database, and the tests share no
setup code.

### What `CollectionTests` covers

1. An empty name throws `CollectionRuleException`.
2. An 81-character name throws `CollectionRuleException`.
3. Adding a 51st unique quote throws `CollectionRuleException`.
4. Adding the same quote ID twice throws `CollectionRuleException`.
5. Removing a quote that isn't in the collection throws
   `CollectionItemNotFoundException`.
6. Adding a quote and then removing it leaves zero items.

Several rules throw the same exception type, so each test also checks the
exception message. That shows which rule failed.

### Removing a missing quote

`Collection.RemoveItem` used to return `false` when the quote wasn't in the
collection. It now throws `CollectionItemNotFoundException`, which records the
missing `QuoteId`. This exception is separate from `CollectionRuleException`:
the API turns rule violations into `400 Bad Request`, and a missing item
should not become a 400.

The API response is unchanged. `DELETE /api/collections/{id}/items/{quoteId}`
catches `CollectionItemNotFoundException` and returns `404 Not Found`, and a
successful removal still returns `204 No Content`.
`QuotesApi.Tests/CollectionRemoveItemTests.cs` checks both responses against
the running API.

### Run the domain tests

From `DAY2/QuotesAPI` (the folder containing `QuotesApi.csproj`):

```cmd
dotnet test Tests.Domain
```

Example result:

```text
Passed!  - Failed:     0, Passed:     6, Skipped:     0, Total:     6, Duration: 102 ms - Tests.Domain.dll (net10.0)
```

To see how long each test took, add a console logger:

```cmd
dotnet test Tests.Domain --logger "console;verbosity=normal"
```

Output from the first run after a fresh build:

```text
  Passed CollectionTests.AddingSameQuoteTwiceThrows [330 ms]
  Passed CollectionTests.RemovingMissingItemThrows [9 ms]
  Passed CollectionTests.Adding51stUniqueQuoteThrows [2 ms]
  Passed CollectionTests.NameOf81CharactersThrows [2 ms]
  Passed CollectionTests.AddingThenRemovingItemLeavesZeroItems [9 ms]
  Passed CollectionTests.EmptyNameThrows [1 ms]
Test Run Successful.
Total tests: 6
     Passed: 6
 Total time: 2.5266 Seconds
```

### How long the tests take

The output can report three different times:

- **Sum of the individual test times:** add up the `[... ms]` values. This
  counts only the six test methods.
- **`Duration`** in the `Passed!` line: the whole test run, including finding
  the tests.
- **`Total time`**: the whole command, including starting the test process.

Measured so far (a dash means that run didn't show this time):

| Run | Sum of test times | `Duration` | `Total time` |
| --- | --- | --- | --- |
| First run after a fresh build (output above) | 353 ms | – | 2.53 s |
| `dotnet test Tests.Domain` (output above) | – | 102 ms | – |
| Earlier run, with the console logger | about 68 ms | – | 1.85 s |
| Earlier run, `dotnet test Tests.Domain` | – | 392 ms | – |

The target is under 50 ms for the domain suite. **No measurement meets it.**
The closest is the sum of the test times in the earlier logger run, at about
68 ms.

Almost all of that time is spent the first time a Fluent Assertions check
runs, whichever test that happens to be (`AddingSameQuoteTwiceThrows` above).
That one-time setup cost was 330 ms in the first run after a build and about
53 ms in later runs. The `Collection` rules themselves take 1 to 9 ms per test.
