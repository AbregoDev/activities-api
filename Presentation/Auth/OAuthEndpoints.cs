using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Presentation.Auth;

public sealed class OAuthOptions
{
    public string Password { get; set; } = "";
    public string SigningKey { get; set; } = "";
    public string? PublicBaseUrl { get; set; }
    public string[] AllowedRedirectUris { get; set; } =
    [
        "https://claude.ai/api/mcp/auth_callback",
        "https://claude.com/api/mcp/auth_callback",
    ];
}

/// <summary>
/// Minimal single-user OAuth 2.1 server (authorization code + PKCE, refresh tokens).
/// Codes and tokens are stateless signed JWTs.
/// </summary>
public static class OAuthEndpoints
{
    private const string Issuer = "activities-api";
    private const string Audience = "activities-mcp";
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AccessLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);

    public static IServiceCollection AddMcpOAuth(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        var options = config.GetSection("Auth").Get<OAuthOptions>() ?? new OAuthOptions();
        if (string.IsNullOrWhiteSpace(options.Password) || options.SigningKey.Length < 32)
        {
            throw new InvalidOperationException(
                "Auth:Password and Auth:SigningKey (at least 32 characters) must be configured.");
        }

        services.AddSingleton(options);
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = ValidationParameters(options, "access");
                o.Events = new JwtBearerEvents
                {
                    OnChallenge = ctx =>
                    {
                        var metadata = $"{BaseUrl(ctx.HttpContext, options)}/.well-known/oauth-protected-resource";
                        ctx.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{metadata}\"";
                        return Task.CompletedTask;
                    },
                };
            });
        services.AddAuthorization();
        return services;
    }

    public static IEndpointRouteBuilder MapMcpOAuth(this IEndpointRouteBuilder app)
    {
        app.MapGet("/.well-known/oauth-protected-resource", (HttpContext ctx, OAuthOptions o) =>
        {
            var b = BaseUrl(ctx, o);
            return Results.Json(new
            {
                resource = $"{b}/mcp",
                authorization_servers = new[] { b },
                bearer_methods_supported = new[] { "header" },
            });
        });
        app.MapGet("/.well-known/oauth-protected-resource/mcp", (HttpContext ctx, OAuthOptions o) =>
            Results.Redirect("/.well-known/oauth-protected-resource"));

        app.MapGet("/.well-known/oauth-authorization-server", (HttpContext ctx, OAuthOptions o) =>
        {
            var b = BaseUrl(ctx, o);
            return Results.Json(new
            {
                issuer = b,
                authorization_endpoint = $"{b}/authorize",
                token_endpoint = $"{b}/token",
                registration_endpoint = $"{b}/register",
                response_types_supported = new[] { "code" },
                grant_types_supported = new[] { "authorization_code", "refresh_token" },
                code_challenge_methods_supported = new[] { "S256" },
                token_endpoint_auth_methods_supported = new[] { "none" },
            });
        });

        app.MapPost("/register", async (HttpContext ctx, OAuthOptions o) =>
        {
            var body = await ctx.Request.ReadFromJsonAsync<Dictionary<string, System.Text.Json.JsonElement>>();
            var redirects = body is not null && body.TryGetValue("redirect_uris", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Array
                ? r.EnumerateArray().Select(e => e.GetString() ?? "").ToArray()
                : [];
            if (redirects.Length == 0 || !redirects.All(u => IsRedirectAllowed(o, u)))
            {
                return Results.Json(new { error = "invalid_redirect_uri" }, statusCode: 400);
            }

            return Results.Json(new
            {
                client_id = Guid.NewGuid().ToString("N"),
                redirect_uris = redirects,
                grant_types = new[] { "authorization_code", "refresh_token" },
                response_types = new[] { "code" },
                token_endpoint_auth_method = "none",
            }, statusCode: 201);
        });

        app.MapGet("/authorize", (HttpContext ctx, OAuthOptions o) =>
        {
            var q = ctx.Request.Query;
            var error = ValidateAuthorizeRequest(o, q["response_type"], q["redirect_uri"], q["code_challenge"], q["code_challenge_method"]);
            if (error is not null)
            {
                return Results.Text(error, statusCode: 400);
            }

            return Results.Content(LoginPage(q["client_id"]!, q["redirect_uri"]!, q["state"], q["code_challenge"]!, null), "text/html");
        });

        app.MapPost("/authorize", async (HttpContext ctx, OAuthOptions o) =>
        {
            var f = await ctx.Request.ReadFormAsync();
            string clientId = f["client_id"]!, redirectUri = f["redirect_uri"]!, challenge = f["code_challenge"]!;
            string? state = f["state"];

            var error = ValidateAuthorizeRequest(o, "code", redirectUri, challenge, "S256");
            if (error is not null)
            {
                return Results.Text(error, statusCode: 400);
            }

            if (!FixedEquals(f["password"].ToString(), o.Password))
            {
                await Task.Delay(1000);
                return Results.Content(LoginPage(clientId, redirectUri, state, challenge, "Incorrect password."), "text/html", statusCode: 401);
            }

            var code = CreateToken(o, "code", CodeLifetime, new Claim("redirect_uri", redirectUri), new Claim("code_challenge", challenge), new Claim("client_id", clientId));
            var sep = redirectUri.Contains('?') ? '&' : '?';
            var location = $"{redirectUri}{sep}code={Uri.EscapeDataString(code)}";
            if (!string.IsNullOrEmpty(state))
            {
                location += $"&state={Uri.EscapeDataString(state)}";
            }

            return Results.Redirect(location);
        });

        app.MapPost("/token", async (HttpContext ctx, OAuthOptions o) =>
        {
            var f = await ctx.Request.ReadFormAsync();
            var grant = f["grant_type"].ToString();

            if (grant == "authorization_code")
            {
                var principal = await Validate(o, f["code"].ToString(), "code");
                var verifier = f["code_verifier"].ToString();
                if (principal is null || verifier.Length == 0
                    || principal.FindFirstValue("redirect_uri") != f["redirect_uri"].ToString()
                    || principal.FindFirstValue("code_challenge") != Pkce(verifier))
                {
                    return Results.Json(new { error = "invalid_grant" }, statusCode: 400);
                }

                return Results.Json(IssueTokens(o));
            }

            if (grant == "refresh_token")
            {
                var principal = await Validate(o, f["refresh_token"].ToString(), "refresh");
                return principal is null
                    ? Results.Json(new { error = "invalid_grant" }, statusCode: 400)
                    : Results.Json(IssueTokens(o));
            }

            return Results.Json(new { error = "unsupported_grant_type" }, statusCode: 400);
        });

        return app;
    }

    private static object IssueTokens(OAuthOptions o) => new
    {
        access_token = CreateToken(o, "access", AccessLifetime),
        token_type = "Bearer",
        expires_in = (int)AccessLifetime.TotalSeconds,
        refresh_token = CreateToken(o, "refresh", RefreshLifetime),
    };

    private static string? ValidateAuthorizeRequest(OAuthOptions o, string? responseType, string? redirectUri, string? challenge, string? method)
    {
        if (responseType != "code") return "Unsupported response_type.";
        if (string.IsNullOrEmpty(redirectUri) || !IsRedirectAllowed(o, redirectUri)) return "Invalid redirect_uri.";
        if (string.IsNullOrEmpty(challenge) || method != "S256") return "PKCE with S256 is required.";
        return null;
    }

    private static bool IsRedirectAllowed(OAuthOptions o, string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return false;
        if (o.AllowedRedirectUris.Contains(uri, StringComparer.Ordinal)) return true;
        return parsed.IsLoopback && parsed.Scheme is "http" or "https" && string.IsNullOrEmpty(parsed.Fragment);
    }

    private static string BaseUrl(HttpContext ctx, OAuthOptions o) =>
        (o.PublicBaseUrl ?? $"{ctx.Request.Scheme}://{ctx.Request.Host}").TrimEnd('/');

    private static SymmetricSecurityKey Key(OAuthOptions o) => new(Encoding.UTF8.GetBytes(o.SigningKey));

    private static TokenValidationParameters ValidationParameters(OAuthOptions o, string type) => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = Audience,
        IssuerSigningKey = Key(o),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "sub",
        // Prevents a refresh token or auth code from being used as an access token.
        AudienceValidator = (audiences, token, _) =>
            audiences.Contains(Audience) && token is JsonWebToken jwt
            && jwt.TryGetClaim("typ_use", out var c) && c.Value == type,
    };

    private static string CreateToken(OAuthOptions o, string type, TimeSpan lifetime, params Claim[] extra)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = DateTime.UtcNow.Add(lifetime),
            Subject = new ClaimsIdentity([new Claim("sub", "owner"), new Claim("typ_use", type), .. extra]),
            SigningCredentials = new SigningCredentials(Key(o), SecurityAlgorithms.HmacSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private static async Task<ClaimsPrincipal?> Validate(OAuthOptions o, string token, string type)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, ValidationParameters(o, type));
        return result.IsValid ? new ClaimsPrincipal(result.ClaimsIdentity) : null;
    }

    private static string Pkce(string verifier) =>
        Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));

    private static string LoginPage(string clientId, string redirectUri, string? state, string challenge, string? error)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var errorHtml = error is null ? "" : "<p class=\"e\">" + E(error) + "</p>";
        return $$"""
            <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Sign in</title>
            <style>body{font-family:system-ui;max-width:22rem;margin:4rem auto;padding:0 1rem}input,button{width:100%;padding:.6rem;margin:.4rem 0;box-sizing:border-box}.e{color:#b00}</style></head>
            <body><h2>Activities MCP</h2>{{errorHtml}}
            <form method="post" action="/authorize">
            <input type="hidden" name="client_id" value="{{E(clientId)}}">
            <input type="hidden" name="redirect_uri" value="{{E(redirectUri)}}">
            <input type="hidden" name="state" value="{{E(state)}}">
            <input type="hidden" name="code_challenge" value="{{E(challenge)}}">
            <input type="password" name="password" placeholder="Password" autofocus required>
            <button type="submit">Authorize</button></form></body></html>
            """;
    }
}
