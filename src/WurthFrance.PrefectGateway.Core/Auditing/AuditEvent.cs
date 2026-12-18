namespace WurthFrance.PrefectGateway.Core.Auditing;

public enum AuditDecision
{
    Forwarded,
    DeniedUnauthenticated,
    DeniedWorkspace,
    DeniedRoute,
    /// <summary>Objet hors de la portée de l'utilisateur (renvoyé comme 404).</summary>
    DeniedScope,
    /// <summary>Objet visible mais action non autorisée (Run / Cancel), renvoyé comme 403.</summary>
    DeniedAction,
    /// <summary>Corps de requête refusé (JSON invalide, critère obligatoire absent, trop gros).</summary>
    DeniedRequest,
    UpstreamError,
}

public sealed record AuditEvent(
    DateTimeOffset Timestamp,
    string? UserId,
    string? ApiKeyId,
    string WorkspaceId,
    string Method,
    string Path,
    string? RouteName,
    AuditDecision Decision,
    int StatusCode,
    TimeSpan Duration);

public interface IAuditSink
{
    ValueTask WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default);
}
