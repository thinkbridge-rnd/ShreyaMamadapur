using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace QuotesApi;

public static class AuthExtensions
{
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration config)
    {
        // Fails at startup, with a clear message, if the settings are missing or the key is weak.
        services.Configure<JwtOptions>(config.GetSection(JwtOptions.SectionName));
        services.AddOptions<JwtOptions>()
            .Validate(jwt => jwt.AccessTokenLifetime >= TimeSpan.FromSeconds(1)
                    && jwt.AccessTokenLifetime <= TimeSpan.FromSeconds(int.MaxValue)
                    && jwt.AccessTokenLifetime.Ticks % TimeSpan.TicksPerSecond == 0,
                "Jwt:AccessTokenLifetime must be a positive whole number of seconds that fits in expires_in.")
            .Validate(jwt => !string.IsNullOrWhiteSpace(jwt.Issuer)
                    && !string.IsNullOrWhiteSpace(jwt.Audience),
                "Jwt:Issuer and Jwt:Audience are required.")
            .Validate(jwt => jwt.TryGetKeyBytes(out _),
                "Jwt:SigningKey must be a base64 string of at least 32 random bytes (256 bits). " +
                "Set it with 'dotnet user-secrets' or the Jwt__SigningKey environment variable.")
            .ValidateOnStart();

        services.AddOptions<EntraIdOptions>()
            .BindConfiguration(EntraIdOptions.SectionName)
            .Validate(entra => Guid.TryParse(entra.TenantId, out _)
                    && Guid.TryParse(entra.ClientId, out _),
                "EntraId:TenantId and EntraId:ClientId must be set to the tenant ID and the " +
                "API's application (client) ID (both GUIDs).")
            .ValidateOnStart();

        services.AddAuthentication(AuthSchemes.Selector)
            .AddPolicyScheme(AuthSchemes.Selector, "Internal or Entra ID bearer token", options =>
            {
                options.ForwardDefaultSelector = SelectHandler;
            })
            .AddJwtBearer(AuthSchemes.Internal)
            .AddJwtBearer(AuthSchemes.Entra);

        services.AddOptions<JwtBearerOptions>(AuthSchemes.Internal)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                JwtOptions jwt = jwtOptions.Value;

                // Keep claim names as they appear in the token ("sub", "email").
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(jwt.GetKeyBytes()),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    // No grace period: a token stops working when its 15 minutes are up.
                    ClockSkew = TimeSpan.Zero
                };
            });

        services.AddOptions<JwtBearerOptions>(AuthSchemes.Entra)
            .Configure<IOptions<EntraIdOptions>>((bearer, entraOptions) =>
            {
                EntraIdOptions entra = entraOptions.Value;

                // Signing keys come from the tenant's OpenID Connect metadata.
                bearer.Authority = entra.Authority;
                bearer.Audience = entra.ClientId;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    ValidateIssuer = true,
                    ValidIssuer = entra.Issuer,
                    ValidateAudience = true,
                    ValidAudience = entra.ClientId,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    NameClaimType = "name"
                };
            });

        services.AddAuthorization();
        services.AddOptions<AuthorizationOptions>()
            .Configure<IOptions<JwtOptions>, IOptions<EntraIdOptions>>((authorization, jwt, entra) =>
            {
                string internalIssuer = jwt.Value.Issuer;
                string entraIssuer = entra.Value.Issuer;

                authorization.AddPolicy(AuthPolicies.InternalUser, policy => policy
                    .RequireAuthenticatedUser()
                    .RequireClaim(JwtRegisteredClaimNames.Iss, internalIssuer));

                authorization.AddPolicy(AuthPolicies.EntraAccessAsUser, policy => policy
                    .RequireAuthenticatedUser()
                    .RequireClaim(JwtRegisteredClaimNames.Iss, entraIssuer)
                    .RequireAssertion(context => HasScope(context.User, EntraIdOptions.AccessAsUserScope)));
            });

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddSingleton<TokenService>();
        services.AddScoped<RefreshTokenService>();

        return services;
    }

    // Chooses the handler from the token's issuer. The token is only read here, not
    // trusted: the chosen handler still validates its signature, issuer, audience
    // and lifetime. Anything that isn't an Entra token goes to the internal handler.
    private static string SelectHandler(HttpContext context)
    {
        string? authorization = context.Request.Headers.Authorization;
        const string prefix = "Bearer ";
        if (authorization is null || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthSchemes.Internal;
        }

        string token = authorization[prefix.Length..].Trim();
        var reader = new JsonWebTokenHandler();
        if (!reader.CanReadToken(token))
        {
            return AuthSchemes.Internal;
        }

        try
        {
            string entraIssuer = context.RequestServices
                .GetRequiredService<IOptions<EntraIdOptions>>().Value.Issuer;
            return reader.ReadJsonWebToken(token).Issuer == entraIssuer
                ? AuthSchemes.Entra
                : AuthSchemes.Internal;
        }
        catch (ArgumentException)
        {
            return AuthSchemes.Internal;
        }
    }

    // Entra puts delegated scopes in "scp", separated by spaces.
    private static bool HasScope(System.Security.Claims.ClaimsPrincipal user, string scope) =>
        user.FindAll("scp")
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal);
}
