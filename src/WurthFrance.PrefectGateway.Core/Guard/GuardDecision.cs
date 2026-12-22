using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;

namespace WurthFrance.PrefectGateway.Core.Guard;

/// <summary>
/// Une requête vers l'API Prefect d'un workspace, d'où qu'elle vienne :
/// le proxy (client Python, appels HTTP) ou l'interface web (appels en mémoire).
/// </summary>
/// <param name="User">Utilisateur authentifié.</param>
/// <param name="WorkspaceId">Identifiant du workspace (segment d'URL).</param>
/// <param name="Method">Méthode HTTP ("GET", "POST"…).</param>
/// <param name="Path">Chemin relatif à l'API Prefect, ex. "deployments/filter".</param>
/// <param name="ReadBody">Lit le corps JSON de la requête. Appelé seulement si la règle de la route en a besoin.</param>
public sealed record GuardRequest(
    GatewayUser User,
    string WorkspaceId,
    string Method,
    string? Path,
    Func<CancellationToken, Task<byte[]>> ReadBody);

/// <summary>Résultat de l'inspection d'une réponse Prefect avant de la renvoyer.</summary>
public enum ResponseVerdict
{
    Allow,

    /// <summary>Objet hors de portée : remplacé par un 404.</summary>
    Deny,

    /// <summary>Vérification impossible (Prefect injoignable…) : refus par défaut, 502.</summary>
    Unavailable,
}

/// <summary>Inspecte le corps (JSON) d'une réponse Prefect réussie.</summary>
public delegate ValueTask<ResponseVerdict> ResponseInspector(byte[] body, CancellationToken cancellationToken);

/// <summary>Décision de la garde : la requête est refusée, ou autorisée avec ce qu'il faut envoyer à Prefect.</summary>
public abstract record GuardDecision(string? RouteName)
{
    /// <summary>
    /// Requête refusée. <paramref name="Detail"/> est le message renvoyé au format Prefect
    /// (<c>{"detail": "..."}</c>).
    /// </summary>
    public sealed record Denied(int StatusCode, string Detail, AuditDecision Audit, string? RouteName = null)
        : GuardDecision(RouteName);

    /// <summary>Requête autorisée.</summary>
    /// <param name="Workspace">Serveur Prefect destinataire.</param>
    /// <param name="EncodedPath">Chemin validé par le catalogue, à utiliser à la place du chemin reçu.</param>
    /// <param name="Body">Corps réécrit à envoyer à la place de l'original ; null : corps d'origine inchangé.</param>
    /// <param name="ForwardQueryString">La query string d'origine peut être transmise.</param>
    /// <param name="CheckResponse">Vérification de la réponse avant de la renvoyer ; null : aucune.</param>
    /// <param name="NotFoundDetail">Message du 404 si la vérification de la réponse refuse l'objet.</param>
    public sealed record Allowed(
        string RouteName,
        PrefectWorkspace Workspace,
        string EncodedPath,
        byte[]? Body,
        bool ForwardQueryString,
        ResponseInspector? CheckResponse,
        string NotFoundDetail)
        : GuardDecision(RouteName)
    {
        /// <summary>Headers à ajouter à la requête envoyée à Prefect (auteur d'un run au lancement).</summary>
        public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    }
}
