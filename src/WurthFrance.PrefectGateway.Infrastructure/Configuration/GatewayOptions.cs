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

    public AccessOptions Access { get; set; } = new();
}

public sealed class AccessOptions
{
    /// <summary>
    /// Durée de cache de la liste des déploiements de chaque workspace (résolution des tags et noms).
    /// Un nouveau déploiement devient visible au plus tard après ce délai.
    /// </summary>
    public int DeploymentCacheSeconds { get; set; } = 60;
}

public sealed class WorkspaceOptions
{
    public string? Name { get; set; }

    /// <summary>URL de base de l'API Prefect, ex. "http://prefect:4200/api".</summary>
    public string ApiUrl { get; set; } = "";

    /// <summary>PREFECT_SERVER_API_AUTH_STRING du serveur ("user:password"). À fournir via un secret.</summary>
    public string? AuthString { get; set; }

    /// <summary>
    /// Droits sur les déploiements du workspace. Aucun droit = workspace invisible pour tous.
    /// </summary>
    public List<GrantOptions> Grants { get; set; } = [];
}

/// <summary>
/// Un droit : qui ("user:{id}", "group:{nom}"), sur quels déploiements, pour quelles actions.
/// </summary>
public sealed class GrantOptions
{
    public List<string> Principals { get; set; } = [];

    public DeploymentSelectorOptions Deployments { get; set; } = new();

    /// <summary>"View", "Run", "Cancel", "ChangeState". Les trois derniers impliquent View. Vide = View.</summary>
    /// <remarks>Pas de valeur par défaut dans la liste : le binder de configuration ajouterait à la suite.</remarks>
    public List<string> Actions { get; set; } = [];
}

/// <summary>Un déploiement est retenu s'il correspond à au moins un critère.</summary>
public sealed class DeploymentSelectorOptions
{
    /// <summary>Tous les déploiements du workspace.</summary>
    public bool All { get; set; }

    /// <summary>Tags Prefect (sensibles à la casse), ex. "gw:finance".</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>Noms complets "flux/déploiement".</summary>
    public List<string> Names { get; set; } = [];

    public List<Guid> Ids { get; set; } = [];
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
