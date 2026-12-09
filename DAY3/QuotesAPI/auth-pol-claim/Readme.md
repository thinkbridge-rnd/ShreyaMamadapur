# Quotes API with Microsoft Entra ID

Day 3 adds Microsoft Entra ID to the existing .NET 10 Quotes API. Entra users
can call the protected identity endpoint. Internal users continue to get JWTs
from the API for creating and deleting quotes. The app uses SQLite and EF Core.


The app applies pending database migrations at startup, including the one that
creates the `Users` table.

## Endpoints

| Endpoint | Token required? |
| --- | --- |
| `POST /api/auth/login` | No |
| `GET /api/quotes`, `GET /api/quotes/{id}` | No |
| `POST /api/quotes`, `DELETE /api/quotes/{id}` | Internal JWT from `/api/auth/login` (an Entra token gets `403`) |
| `/api/collections` endpoints | No |
| `GET /api/me` | Entra access token with `access_as_user` (an internal JWT gets `403`) |

## Setup

Run these commands in PowerShell from the folder containing `QuotesApi.csproj`
(`DAY3/QuotesAPI/entra-id` in the repository).

### 1. Set the signing key (once per machine)

Tokens are signed with HS256 using a 256-bit key, read from `Jwt:SigningKey`.
The key is never committed: `appsettings.json` holds only the issuer and
audience. For local development, store the key with .NET user secrets, which
live in your user profile, outside the repository:

```powershell
$bytes = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($bytes))
```

This generates a random key and saves it without printing it. To use a key you
already have, run `dotnet user-secrets set "Jwt:SigningKey" "<base64-signing-key>"`.

Outside Development, set the `Jwt__SigningKey` environment variable instead.
The app refuses to start if the key is missing or shorter than 32 bytes.

### 2. Create a local user (for internal JWT testing)

```powershell
dotnet run -- create-user you@example.com
```

The command asks for a password (at least 12 characters) without showing it,
stores only its BCrypt hash in the `Users` table, and exits. Run it again with
the same email to reset the password. The password is never passed on the
command line, so it doesn't end up in your shell history.

### 3. Configure Microsoft Entra ID

In the Quotes API app registration, copy the **Directory (tenant) ID** and
**Application (client) ID** from **Overview**. Under **Expose an API**, add the
delegated scope `access_as_user` and copy its full value, usually
`api://<api-client-id>/access_as_user`. In the API registration manifest, set
`api.requestedAccessTokenVersion` to `2`.

Save the IDs from the API registration in local user secrets:

```powershell
dotnet user-secrets set "EntraId:TenantId" "<tenant-id>"
dotnet user-secrets set "EntraId:ClientId" "<api-client-id>"
```

`appsettings.json` keeps both values empty, so they stay out of the repository.
The app refuses to start unless both are set to GUIDs.

The default `Bearer` scheme reads each token's issuer without trusting it. A
token issued by `https://login.microsoftonline.com/<tenant-id>/v2.0` goes to the
Entra handler; everything else, including a request with no token, goes to the
internal JWT handler. The selected handler then checks the signature, issuer,
audience and expiry. The Entra handler gets signing keys from the tenant's
OpenID Connect metadata and expects the API client ID as the audience.
`GET /api/me` also requires `access_as_user` in the token's `scp` claim.

### 4. Start the API

```powershell
dotnet run
```

Leave it running. It listens on `http://localhost:5250`; if it prints a
different port, change `$baseUrl` below. Open a second PowerShell window in the
same folder for the next steps.

```powershell
$baseUrl = "http://localhost:5250"
```

## Verify Entra authentication

With the API running, run this in the second PowerShell window. Use the URL the
API printed, your tenant ID, and the full scope from step 3:

```powershell
$baseUrl = 'http://localhost:5250'
$tenantId = '<tenant-id>'
$scope = 'api://<api-client-id>/access_as_user'

# Expected: 401 Unauthorized
curl.exe -i "$baseUrl/api/me"

az login --tenant $tenantId --scope $scope --allow-no-subscriptions

$entraToken = az account get-access-token --tenant $tenantId --scope $scope --query accessToken -o tsv
if ($LASTEXITCODE -ne 0 -or -not $entraToken) {
    throw 'Azure CLI did not return an access token.'
}

# Expected: 200 OK
curl.exe -i "$baseUrl/api/me" -H "Authorization: Bearer $entraToken"
```

If Azure CLI prompts for a tenant selection, accept the selected tenant. If
Entra returns `AADSTS65001`, run `az logout`, repeat the scoped `az login`, and
accept the consent prompt. If your tenant requires approval, ask an Entra
administrator to authorize Microsoft Azure CLI
(`04b07795-8ddb-461a-bbee-02f9e1bf7b46`) for `access_as_user`.

In the live PowerShell test, the request without a token returned
`401 Unauthorized` and the request with the Entra token returned `200 OK`.
Selected fields from the `200` response:

```json
{"authenticatedBy":"entra-id","scopes":"access_as_user"}
```

The full response also contains `name`, `preferredUsername`, `objectId` and
`tenantId`. Redact them, and never paste the token, when sharing test output.

The automated tests also confirm that an internal JWT gets `403 Forbidden` on
`/api/me`, and an Entra token gets `403 Forbidden` when creating or deleting a
quote: quote writes still require the internal JWT.

## Sign in with the internal JWT

```powershell
$password = [Net.NetworkCredential]::new("", (Read-Host "Password" -AsSecureString)).Password
$loginBody = @{ email = "you@example.com"; password = $password } | ConvertTo-Json -Compress
$login = $loginBody | curl.exe -s -X POST "$baseUrl/api/auth/login" -H "Content-Type: application/json" --data-binary "@-" | ConvertFrom-Json
$token = $login.access_token
```

`Read-Host` hides the password as you type it. A successful login returns
`200 OK` with this body:

```json
{"access_token":"<redacted>","refresh_token":"<redacted>","expires_in":900}
```

Wrong credentials return `401 Unauthorized`.

- **`access_token`**: send it as `Authorization: Bearer <access token>` on
  `POST` and `DELETE /api/quotes`. It lasts 15 minutes (`expires_in` is 900
  seconds), with no grace period. The API checks its signature, issuer,
  audience and expiry.
- **`refresh_token`**: a random value that the server doesn't store. The
  refresh endpoint is not implemented, so this token can't be used for
  anything. When the access token expires, sign in again.

## Create a quote: the three cases

All three requests send the same payload:

```powershell
$quote = '{"author":"Anonymous","text":"Start small."}'
```

These responses were recorded from the running API, with tokens redacted.

### 1. No token: 401 Unauthorized

```powershell
$quote | curl.exe -s -i -X POST "$baseUrl/api/quotes" -H "Content-Type: application/json" --data-binary "@-"
```

```text
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Tue, 08 Dec 2026 10:01:02 GMT
Server: Kestrel
WWW-Authenticate: Bearer
```

### 2. Valid token: 200 OK with a Location header

```powershell
$quote | curl.exe -s -i -X POST "$baseUrl/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer $token" --data-binary "@-"
```

```text
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
Date: Tue, 08 Dec 2026 10:01:03 GMT
Server: Kestrel
Location: /api/quotes/1
Transfer-Encoding: chunked

{"id":1,"author":"Anonymous","text":"Start small."}
```

### 3. Expired token: 401 Unauthorized

Keep a token for more than 15 minutes, then send the same request with it:

```powershell
$expiredToken = $token   # wait 15 minutes after signing in
$quote | curl.exe -s -i -X POST "$baseUrl/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer $expiredToken" --data-binary "@-"
```

```text
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Tue, 08 Dec 2026 10:01:04 GMT
Server: Kestrel
WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired at '12/08/2026 10:00:02'"
```

The `WWW-Authenticate` header gives the reason: the token's expiry time has
passed.

## Other quote requests

Reading quotes is public:

```powershell
curl.exe -s -i "$baseUrl/api/quotes?page=1&size=10"
curl.exe -s -i "$baseUrl/api/quotes/1"
```

Deleting a quote needs the token and returns `204 No Content`:

```powershell
curl.exe -s -i -X DELETE "$baseUrl/api/quotes/1" -H "Authorization: Bearer $token"
```

## Run the tests

```powershell
dotnet test QuotesApi.Tests
```

Day 3 implementation verification reported 14 passing tests.

The tests cover:
- login returning a 15-minute HS256 token with the right issuer and audience;
- `401` for a wrong password or unknown email;
- `401` for `POST` and `DELETE` without a token, while `GET` stays public;
- `200` for `POST` and `204` for `DELETE` with a valid token;
- `401` with an "expired" `WWW-Authenticate` header for an expired token;
- collection behavior;
- Entra scope checks, invalid tokens, and internal-only quote writes.

The tests use local signing keys and temporary databases. The Entra tests use locally signed tokens. Use the live check above to verify your tenant setup.
