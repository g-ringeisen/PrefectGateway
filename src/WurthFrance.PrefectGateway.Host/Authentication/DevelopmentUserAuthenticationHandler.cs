using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.Host.Authentication;

/// <summary>
/// Section "Authentication:DevelopmentUser" : utilisateur fictif pour essayer l'interface en local sans
/// fournisseur OIDC. Refusée au démarrage hors de l'environnement Development.
/// </summary>
public sealed class DevelopmentUserOptions
{
    public const string SectionName = "Authentication:DevelopmentUser";

    public string? UserId { get; set; }
    public string? DisplayName { get; set; }
    public List<string> Groups { get; set; } = [];

    public bool IsEnabled => !string.IsNullOrWhiteSpace(UserId);
}

/// <summary>Authentifie toute requête sans header Authorization comme l'utilisateur de développement.</summary>
public sealed class DevelopmentUserAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    DevelopmentUserOptions user)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevelopmentUser";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new List<Claim>
        {
            new(GatewayClaimTypes.UserId, user.UserId!),
            new(GatewayClaimTypes.DisplayName, user.DisplayName ?? user.UserId!),
        };
        claims.AddRange(user.Groups.Select(g => new Claim(GatewayClaimTypes.Group, g)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
