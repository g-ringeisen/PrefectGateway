using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Host.Http;

namespace WurthFrance.PrefectGateway.Host.Authentication;

/// <summary>
/// Authentifie <c>Authorization: Bearer pgw_...</c>, ce que le client Python envoie quand
/// PREFECT_API_KEY est défini.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IApiKeyStore apiKeyStore,
    TimeProvider timeProvider,
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(header))
            return AuthenticateResult.NoResult();

        const string bearer = "Bearer ";
        if (!header.StartsWith(bearer, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.Fail("Unsupported authorization scheme.");

        var token = header[bearer.Length..].Trim();
        if (!ApiKeyFormat.LooksLikeApiKey(token))
            return AuthenticateResult.Fail("Invalid API key.");

        var record = await apiKeyStore.FindByHashAsync(ApiKeyFormat.Hash(token), Context.RequestAborted);
        if (record is null)
            return AuthenticateResult.Fail("Invalid API key.");
        if (record.IsExpired(timeProvider.GetUtcNow()))
            return AuthenticateResult.Fail("API key expired.");

        var claims = new List<Claim>
        {
            new(GatewayClaimTypes.UserId, record.UserId),
            new(GatewayClaimTypes.DisplayName, record.DisplayName),
            new(GatewayClaimTypes.ApiKeyId, record.KeyId),
        };
        claims.AddRange(record.Groups.Select(g => new Claim(GatewayClaimTypes.Group, g)));

        var identity = new ClaimsIdentity(claims, SchemeName, GatewayClaimTypes.DisplayName, null);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        var result = await HandleAuthenticateOnceSafeAsync();
        var detail = result.Failure?.Message ?? "Authentication required: set PREFECT_API_KEY to a PrefectGateway API key.";
        await PrefectErrors.WriteAsync(Context, StatusCodes.Status401Unauthorized, detail);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        PrefectErrors.WriteAsync(Context, StatusCodes.Status403Forbidden, "Forbidden.");
}
