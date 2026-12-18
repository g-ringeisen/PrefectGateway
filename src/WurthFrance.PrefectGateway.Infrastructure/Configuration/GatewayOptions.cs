namespace WurthFrance.PrefectGateway.Infrastructure.Configuration;

/// <summary>
/// Section de configuration "Gateway".
/// Phase 1 : workspaces et clés API sont déclarés en configuration (appsettings, user-secrets,
/// variables d'environnement). Les implémentations pourront passer en base de données
/// sans toucher au reste, puisqu'elles sont derrière les interfaces du Core.
/// </summary>
public sealed class GatewayOptions
{
    public const string SectionName = "Gateway";

    /// <summary>Clé = identifiant du workspace dans l'URL (ex. "production").</summary>
    public Dictionary<string, WorkspaceOptions> Workspaces { get; set; } = new(StringComparer.Ordinal);

    public List<ApiKeyOptions> ApiKeys { get; set; } = [];
}

public sealed class WorkspaceOptions
{
    public string? Name { get; set; }

    /// <summary>URL de base de l'API Prefect, ex. "http://prefect:4200/api".</summary>
    public string ApiUrl { get; set; } = "";

    /// <summary>PREFECT_SERVER_API_AUTH_STRING du serveur ("user:password"). À fournir via un secret.</summary>
    public string? AuthString { get; set; }

    /// <summary>
    /// Qui peut utiliser ce workspace : "user:{id}" ou "group:{nom}". Vide = personne.
    /// Provisoire : remplacé en phase 2 par les droits par déploiement.
    /// </summary>
    public List<string> AllowedPrincipals { get; set; } = [];
}

public sealed class ApiKeyOptions
{
    /// <summary>Identifiant lisible de la clé (journalisé), ex. "alice-laptop".</summary>
    public string Id { get; set; } = "";

    public string UserId { get; set; } = "";

    public string? DisplayName { get; set; }

    public List<string> Groups { get; set; } = [];

    /// <summary>SHA-256 hexadécimal de la clé (voir ApiKeyFormat.Hash). La clé elle-même n'est jamais stockée.</summary>
    public string Hash { get; set; } = "";

    public DateTimeOffset? ExpiresAt { get; set; }
}
