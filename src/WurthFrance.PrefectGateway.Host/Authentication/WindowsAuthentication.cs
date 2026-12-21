using System.Runtime.Versioning;
using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;

namespace WurthFrance.PrefectGateway.Host.Authentication;

/// <summary>
/// Section "Authentication:Windows" : connexion à l'interface avec le compte Windows (Kerberos ou NTLM).
/// Au choix avec OIDC, jamais les deux.
/// </summary>
public sealed class WindowsOptions
{
    public const string SectionName = "Authentication:Windows";

    public bool Enabled { get; set; }
}

/// <summary>
/// L'authentification Windows ne sert qu'à la connexion (/gateway/login), qui ouvre ensuite la même
/// session par cookie qu'avec OIDC : aucune négociation sur les autres requêtes ni sur le WebSocket.
/// </summary>
public static class WindowsAuthentication
{
    /// <summary>Vrai pour un header Authorization de l'authentification Windows (et non une clé API).</summary>
    public static bool IsWindowsHeader(string authorization) =>
        HasScheme(authorization, "Negotiate") || HasScheme(authorization, "NTLM");

    private static bool HasScheme(string authorization, string scheme) =>
        authorization.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)
        && (authorization.Length == scheme.Length || authorization[scheme.Length] == ' ');

    public static async Task LoginAsync(HttpContext context, string redirect, IOptionsMonitor<GatewayOptions> gateway)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(); // déjà refusé au démarrage

        var result = await context.AuthenticateAsync(NegotiateDefaults.AuthenticationScheme);
        if (result.Principal?.Identity is not WindowsIdentity { IsAuthenticated: true } identity)
        {
            await context.ChallengeAsync(NegotiateDefaults.AuthenticationScheme);
            // Visible seulement si l'utilisateur annule la demande d'identifiants du navigateur.
            await WriteTextAsync(context, "Authentification Windows requise.");
            return;
        }

        // Windows peut ouvrir une session Invité pour un compte inconnu : ce n'est pas une identité.
        if (identity.IsGuest || identity.IsAnonymous)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await WriteTextAsync(context, "Compte Windows refusé.");
            return;
        }

        var principals = gateway.CurrentValue.Workspaces.Values.SelectMany(w => w.Grants).SelectMany(g => g.Principals);
        var user = CreatePrincipal(identity.Name, GroupNames(identity), principals);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, user);
        context.Response.Redirect(redirect);
    }

    /// <summary>
    /// Traduit le compte Windows en claims gateway (pgw:*). Seuls les groupes cités dans les droits sont
    /// gardés : un compte de domaine peut en avoir des centaines, trop pour un cookie.
    /// </summary>
    public static ClaimsPrincipal CreatePrincipal(string accountName, IEnumerable<string> groups, IEnumerable<string> grantPrincipals)
    {
        const string groupPrefix = "group:";
        var usedGroups = grantPrincipals
            .Where(p => p.StartsWith(groupPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(p => p[groupPrefix.Length..])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var claims = new List<Claim>
        {
            new(GatewayClaimTypes.UserId, accountName),
            new(GatewayClaimTypes.DisplayName, accountName[(accountName.LastIndexOf('\\') + 1)..]),
        };
        claims.AddRange(groups.Where(usedGroups.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(g => new Claim(GatewayClaimTypes.Group, g)));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, NegotiateDefaults.AuthenticationScheme, GatewayClaimTypes.DisplayName, null));
    }

    /// <summary>Groupes du compte : nom complet ("DOMAINE\groupe") et SID, tous deux utilisables dans les droits.</summary>
    [SupportedOSPlatform("windows")]
    private static List<string> GroupNames(WindowsIdentity identity)
    {
        if (identity.Groups is not { } sids)
            return [];
        // Une seule résolution pour tous les groupes ; un SID sans nom est laissé tel quel.
        return [.. sids.Select(s => s.Value), .. sids.Translate(typeof(NTAccount), forceSuccess: false).Select(n => n.Value)];
    }

    private static Task WriteTextAsync(HttpContext context, string text)
    {
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(text);
    }
}
