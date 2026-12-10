# Day 4 Task 7 — Configuration done right

The Quotes API binds the `Jwt` section to [JwtOptions](Auth/JwtOptions.cs) and validates it at startup. [TokenService](Auth/TokenService.cs) reads `IOptions<JwtOptions>` to set the JWT expiration and supply the `expires_in` value returned by login and refresh.

| Configuration source | Access-token lifetime |
| --- | --- |
| Environment variable `Jwt__AccessTokenLifetime` | Your override, for example `00:05:00` |
| [appsettings.Development.json](appsettings.Development.json) | `00:20:00` in Development |
| [appsettings.json](appsettings.json) | `00:15:00` by default |

ASP.NET Core loads these sources in reverse table order, so the first matching value in the table wins. Development user secrets also take priority over JSON and sit below environment variables.

[DI registration](Extensions/AuthExtensions.cs) uses `services.Configure<JwtOptions>(config.GetSection(JwtOptions.SectionName))`. `IOptions<T>` provides a cached value. Use `IOptionsSnapshot<T>` in scoped services for a fresh snapshot per request and `IOptionsMonitor<T>` in singletons that need change notifications from reloadable configuration sources.

## Supply the signing key

From this directory, use these PowerShell commands for local development.

```powershell
$key = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
dotnet user-secrets set 'Jwt:SigningKey' $key
dotnet user-secrets set 'EntraId:TenantId' '<tenant-guid>'
dotnet user-secrets set 'EntraId:ClientId' '<api-app-guid>'
$env:Jwt__AccessTokenLifetime = '00:05:00'
dotnet run
```

In Azure App Service, set the `Jwt__SigningKey` application setting to `@Microsoft.KeyVault(SecretUri=https://<vault>.vault.azure.net/secrets/<secret>)` and grant the app's managed identity read access to the secret. Store a Base64-encoded random key of at least 32 bytes in Key Vault. App Service resolves the reference and supplies the value to the app.
