# Day 3, Task 3 · Lock Down the Quotes API

This .NET 10 Quotes API supports internal JWTs and Microsoft Entra access
tokens. It checks authorization policies on routes that change data and
rotates refresh tokens for internal callers.

## Authentication and authorization

- Internal users sign in at `POST /api/auth/login`. The API issues an access
  token and a refresh token.
- Browser app users sign in through Microsoft Entra and send their Entra
  access token to the API.
- A protected route returns `401 Unauthorized` for a missing, invalid, or
  expired access token. It returns `403 Forbidden` when a signed-in caller
  fails the required policy.
- Creating a quote requires an internal token with `scope=quotes.write`.
  Deleting a quote requires an internal token and quote ownership.

## Refresh-token rotation

Internal clients send their current refresh token to `POST /api/auth/refresh`:

```json
{
  "refresh_token": "<current refresh token>"
}
```

A successful refresh returns a new access token and a replacement refresh
token. The API stores refresh-token hashes in SQLite and marks each token
as used when it issues a replacement.

```text
Normal rotation: Log in → A → refresh with A → B → refresh with B → C
Reuse detection: Log in → A → refresh with A → B → replay A → 401
                                                    Then try B → 401
```

In the reuse test, B is still unused when A is replayed. B is rejected
because replaying A revoked the entire refresh-token family. Sign in again
to start a new family.

## Run locally

From the folder containing `QuotesApi.csproj`, configure `Jwt:SigningKey`,
`EntraId:TenantId`, and `EntraId:ClientId` using .NET user secrets. The signing
key must be a Base64-encoded value of at least 32 random bytes.

Create a local user, then start the API:

```powershell
dotnet run -- create-user tester@example.com
dotnet run
```

Use the URL printed by the API. It applies pending database migrations
at startup.

## Run integration tests

```powershell
dotnet test .\QuotesApi.Tests\QuotesApi.Tests.csproj
```

The tests use `WebApplicationFactory` and cover these expected results:

| Scenario | Expected result |
| --- | --- |
| Anonymous caller on a protected route | `401 Unauthorized` |
| Signed-in caller without the required permission | `403 Forbidden` |
| Authorized caller creates a quote | `200 OK` |
| Expired access token on a protected route | `401 Unauthorized` |
| Refresh token from a revoked family | `401 Unauthorized` |

The latest local run passed all 36 tests. Manual testing also confirmed
successful rotation and revocation after replay.