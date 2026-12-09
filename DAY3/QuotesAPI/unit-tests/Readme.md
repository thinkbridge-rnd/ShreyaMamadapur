## Day 3 Task 5 — Unit Testing with xUnit

This task adds fast unit tests that run without a database, a web server,
or the network. They use **xUnit** to run the tests, **FluentAssertions**
for readable checks, and **NSubstitute** for fake repositories and a fake
clock (`IClock`), so time-based rules can be tested at exact moments.

Every test follows the same pattern:

- **Arrange, Act, Assert:** each test is split into these three labelled
  steps: set up, run the code, check the result.
- **Naming:** test names follow `Method_StateUnderTest_ExpectedBehavior`,
  for example `GetStatus_ExactlyAtExpiry_IsExpired`.
- **`[Theory]` with `[InlineData]`:** used when several inputs check the
  same rule, such as `null`, `""` and `" "` all counting as a missing author.

### Changes made

Two rules were written inline in an endpoint and a service. They were moved
into small methods so they can be tested on their own. Behavior is unchanged.

| File | Change |
| --- | --- |
| [Domain/Quote.cs](Domain/Quote.cs) | Added `Quote.Create()` to validate and trim the author and text. It returns a quote or validation errors. |
| [Endpoints/QuoteEndpoints.cs](Endpoints/QuoteEndpoints.cs) | Calls `Quote.Create()` in place of the inline validation and creation logic. |
| [Domain/RefreshToken.cs](Domain/RefreshToken.cs) | Added `GetStatus(now)` to classify a token as redeemable, revoked, reused, or expired. |
| [Auth/RefreshTokenService.cs](Auth/RefreshTokenService.cs) | Uses `GetStatus(now)` to decide how to handle the request, including revoking the token family when reuse is detected. |
| [QuotesApi.csproj](QuotesApi.csproj) | Excludes `Quotes.Tests.Unit` files from the API project build. |

### Added unit tests

| File | What it tests |
| --- | --- |
| [Quotes.Tests.Unit/Quotes.Tests.Unit.csproj](Quotes.Tests.Unit/Quotes.Tests.Unit.csproj) | Configures xUnit, FluentAssertions, and NSubstitute. |
| [Quotes.Tests.Unit/Domain/QuoteTests.cs](Quotes.Tests.Unit/Domain/QuoteTests.cs) | Quote creation, trimming, and validation. |
| [Quotes.Tests.Unit/Domain/RefreshTokenTests.cs](Quotes.Tests.Unit/Domain/RefreshTokenTests.cs) | Token status, reuse, and expiry boundaries (one tick before and exactly at expiry). |
| [Quotes.Tests.Unit/Domain/CollectionTests.cs](Quotes.Tests.Unit/Domain/CollectionTests.cs) | Collection naming and item rules. |
| [Quotes.Tests.Unit/Domain/UserTests.cs](Quotes.Tests.Unit/Domain/UserTests.cs) | Email normalization and password hash handling. |
| [Quotes.Tests.Unit/Auth/TokenServiceTests.cs](Quotes.Tests.Unit/Auth/TokenServiceTests.cs) | Token timestamps, claims, generation, and hashing. |
| [Quotes.Tests.Unit/Services/CollectionItemServiceTests.cs](Quotes.Tests.Unit/Services/CollectionItemServiceTests.cs) | Collection item behavior using a fake clock and substitute repositories. |

### Run the tests

From the `unit-tests` folder (the one containing `QuotesApi.csproj`):

```powershell
dotnet test Quotes.Tests.Unit/Quotes.Tests.Unit.csproj
dotnet test QuotesApi.Tests/QuotesApi.Tests.csproj
```

The latest local run passed all 60 unit tests and all 36 integration tests.

### Coverage boundary

The unit tests check the *decision* that a token was reused. The
integration tests verify that the whole token family is then revoked in the
database.

Some validation is still written inline and has no unit tests yet: paging
checks in `QuoteEndpoints.ListAsync`, the login and refresh request checks in
`AuthEndpoints`, and the email and password checks in `CreateUserCommand`.

### What I learned

Business rules that sit inside endpoints or database code are hard to test.
Moving each rule into a small method that takes plain values, such as
`Quote.Create()` and `RefreshToken.GetStatus(now)`, lets unit tests cover
every branch in milliseconds without a database. Database behavior, such as
saving changes in a transaction and revoking a token family, still needs
integration tests against a real database.