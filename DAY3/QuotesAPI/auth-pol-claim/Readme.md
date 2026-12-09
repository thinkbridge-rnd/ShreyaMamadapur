# Quotes API: Authorization Policies and Claims

Day 3, Task 2. This task adds two authorization policies to the .NET 10 Quotes
API (SQLite and EF Core): one that checks a claim in the token and one that
checks who owns a quote.

## Authentication vs. authorization

- **Authentication** confirms who the caller is. The API checks the token's
  signature, issuer, audience and expiry. A missing or invalid token gets
  `401 Unauthorized`.
- **Authorization** checks what that caller can do. A valid token that isn't
  allowed to do something gets `403 Forbidden`.

## Endpoints

| Endpoint | Who can call it |
| --- | --- |
| `POST /api/auth/login` | Anyone |
| `GET /api/quotes`, `GET /api/quotes/{id}` | Anyone |
| `POST /api/quotes` | Internal JWT with `scope=quotes.write` (policy `can-edit-quotes`) |
| `DELETE /api/quotes/{id}` | Internal JWT of the quote's owner (policy `can-delete-own-quotes`) |
| `GET /api/me` | Entra access token with `access_as_user` |

## Policy 1: `can-edit-quotes` (claim-based)

Registered in [Program.cs](Program.cs):

```csharp
options.AddPolicy("can-edit-quotes", policy =>
    policy.RequireClaim("scope", "quotes.write"));
```

The policy passes only when the token has a `scope` claim with the value
`quotes.write`. Tokens from `POST /api/auth/login` include this claim, so
signed-in users can create quotes.

The policy is applied to `POST /api/quotes`. The project has no edit (`PUT` or
`PATCH`) endpoint, so this exercise uses the create route to show the policy.

## Policy 2: `can-delete-own-quotes` (custom, resource-based)

Only the user who created a quote can delete it.

- When a quote is created, the API saves the signed-in user's ID (the token's
  `sub` claim) as the quote's `OwnerId`.
- `QuoteOwnerAuthorizationHandler` in
  [Auth/QuoteOwnerAuthorization.cs](Auth/QuoteOwnerAuthorization.cs) compares
  the signed-in user's ID with `OwnerId`. The policy passes only if they match.

**Why the endpoint loads the quote first:** the owner's ID is stored in the
database, not in the request or the token. A policy attached to the route runs
before the endpoint code, when the quote hasn't been loaded yet. So the delete
endpoint:

1. loads the quote, and returns `404 Not Found` if it doesn't exist;
2. calls `IAuthorizationService.AuthorizeAsync(user, quote, "can-delete-own-quotes")`;
3. returns `403 Forbidden` if the check fails, or deletes the quote and returns
   `204 No Content`.

**Quotes without an owner:** `OwnerId` is nullable, so quotes created before
the `AddQuoteOwner` migration have no owner. The handler never matches them, so
no user can delete them (`403 Forbidden`). New quotes always get an owner.

## The two 403 tests

Both tests are in [QuotesApi.Tests/AuthTests.cs](QuotesApi.Tests/AuthTests.cs).

| Test | What happens | Result |
| --- | --- | --- |
| `QuotePostWithInternalTokenWithoutWriteScopeReturns403` | An internal user with a valid token that has no `scope=quotes.write` claim tries to create a quote. | `403 Forbidden`, and no quote is saved. |
| `UserCannotDeleteQuoteCreatedByAnotherUser` | User A creates a quote. User B, who is signed in, tries to delete it. | `403 Forbidden`, and the quote still exists. |

## Setup

Run these commands in PowerShell from the folder containing `QuotesApi.csproj`
(`day-3/QuotesAPI/auth-pol-claim`). The app applies pending database
migrations at startup.

### 1. Set the signing key (once per machine)

Internal tokens are signed with a 256-bit key stored in .NET user secrets,
outside the repository:

```powershell
$bytes = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($bytes))
```

Outside Development, set the `Jwt__SigningKey` environment variable instead.
The app refuses to start if the key is missing or shorter than 32 bytes.

### 2. Set the Entra ID values

The app refuses to start unless both values are set to GUIDs. Copy them from
the Quotes API app registration's **Overview** page in Microsoft Entra ID:

```powershell
dotnet user-secrets set "EntraId:TenantId" "<tenant-id>"
dotnet user-secrets set "EntraId:ClientId" "<api-client-id>"
```

### 3. Create local users

```powershell
dotnet run -- create-user you@example.com
dotnet run -- create-user other@example.com
```

Each command asks for a password (at least 12 characters) without showing it.
Two users let you try deleting another user's quote.

### 4. Start the API

```powershell
dotnet run
```

It listens on `http://localhost:5250`. If it prints a different port, use that.

## Try it

In a second PowerShell window, sign in and create a quote:

```powershell
$baseUrl = "http://localhost:5250"
$password = [Net.NetworkCredential]::new("", (Read-Host "Password" -AsSecureString)).Password
$loginBody = @{ email = "you@example.com"; password = $password } | ConvertTo-Json -Compress
$token = ($loginBody | curl.exe -s -X POST "$baseUrl/api/auth/login" -H "Content-Type: application/json" --data-binary "@-" | ConvertFrom-Json).access_token

'{"author":"Anonymous","text":"Start small."}' | curl.exe -s -i -X POST "$baseUrl/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer $token" --data-binary "@-"
```

Expected: `200 OK`, with the new quote's URL in the `Location` header. Delete
it with the ID from that URL (`1` here):

```powershell
curl.exe -s -i -X DELETE "$baseUrl/api/quotes/1" -H "Authorization: Bearer $token"
```

With your own token this returns `204 No Content`. With a token for
`other@example.com` it returns `403 Forbidden`.

## Run the tests

From this folder:

```powershell
dotnet test .\QuotesApi.Tests\QuotesApi.Tests.csproj
```

The tests use random signing keys, made-up Entra IDs and temporary databases,
so they don't need the setup above.
