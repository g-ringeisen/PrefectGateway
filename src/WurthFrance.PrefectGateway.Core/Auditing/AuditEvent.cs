namespace WurthFrance.PrefectGateway.Core.Auditing;

public enum AuditDecision
{
    Forwarded,
    DeniedUnauthenticated,
    DeniedWorkspace,
    DeniedRoute,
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
