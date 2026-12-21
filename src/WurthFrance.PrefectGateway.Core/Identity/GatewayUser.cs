using System.Security.Claims;

namespace WurthFrance.PrefectGateway.Core.Identity;

/// <summary>
/// Utilisateur authentifié par la gateway, quel que soit le moyen (OIDC, compte Windows ou clé API).
/// </summary>
public sealed record GatewayUser(string Id, string DisplayName, IReadOnlySet<string> Groups)
{
    public static GatewayUser? FromPrincipal(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
            return null;

        var id = principal.FindFirst(GatewayClaimTypes.UserId)?.Value;
        if (string.IsNullOrEmpty(id))
            return null;

        var name = principal.FindFirst(GatewayClaimTypes.DisplayName)?.Value ?? id;
        var groups = principal.FindAll(GatewayClaimTypes.Group)
            .Select(c => c.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new GatewayUser(id, name, groups);
    }
}

public static class GatewayClaimTypes
{
    public const string UserId = "pgw:user_id";
    public const string DisplayName = "pgw:name";
    public const string Group = "pgw:group";
    public const string ApiKeyId = "pgw:api_key_id";
}
