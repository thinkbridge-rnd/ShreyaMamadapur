# Quotes API: JWT authentication

A .NET 10 minimal API that stores quotes in SQLite using EF Core. This branch
adds JWT bearer authentication: reading quotes is public, and creating or
deleting quotes needs an access token from `POST /api/auth/login`.

The app applies pending database migrations at startup, including the one that
creates the `Users` table.

## Endpoints

| Endpoint | Token required? |
| --- | --- |
| `POST /api/auth/login` | No |
| `GET /api/quotes`, `GET /api/quotes/{id}` | No |
| `POST /api/quotes`, `DELETE /api/quotes/{id}` | Yes, `Authorization: Bearer <access token>` |
| `/api/collections` endpoints | No |

## Setup

Run these commands in PowerShell from the folder containing `QuotesApi.csproj`
(`DAY2/QuotesAPI`).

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

### 2. Create a local user

```powershell
dotnet run -- create-user you@example.com
```

The command asks for a password (at least 12 characters) without showing it,
stores only its BCrypt hash in the `Users` table, and exits. Run it again with
the same email to reset the password. The password is never passed on the
command line, so it doesn't end up in your shell history.

### 3. Start the API

```powershell
dotnet run
```

Leave it running. It listens on `http://localhost:5250`; if it prints a
different port, change `$baseUrl` below. Open a second PowerShell window in the
same folder for the next steps.

```powershell
$baseUrl = "http://localhost:5250"
```

## Sign in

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
$quote = '{"author":"Shreya","text":"Start small."}'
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

{"id":1,"author":"Shreya","text":"Start small."}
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

Verified result:

```text
Passed!  - Failed:     0, Passed:     6, Skipped:     0, Total:     6, Duration: 9 s - QuotesApi.Tests.dll (net10.0)
```

The tests cover:
- login returning a 15-minute HS256 token with the right issuer and audience;
- `401` for a wrong password or unknown email;
- `401` for `POST` and `DELETE` without a token, while `GET` stays public;
- `200` for `POST` and `204` for `DELETE` with a valid token;
- `401` with an "expired" `WWW-Authenticate` header for an expired token;
- an existing collection test.

Each test creates its own random signing key and a temporary database, so it
doesn't need user secrets and doesn't change your local `quotes.db`.
