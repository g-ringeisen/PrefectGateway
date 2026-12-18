using Microsoft.Extensions.Logging;
using WurthFrance.PrefectGateway.Core.Auditing;

namespace WurthFrance.PrefectGateway.Infrastructure.Auditing;

/// <summary>
/// Audit en journal structuré (catégorie "PrefectGateway.Audit"), à router vers le puits
/// de logs de l'entreprise. Une implémentation en base pourra s'y ajouter.
/// </summary>
public sealed partial class LoggerAuditSink : IAuditSink
{
    private readonly ILogger _logger;

    public LoggerAuditSink(ILoggerFactory loggerFactory) =>
        _logger = loggerFactory.CreateLogger("PrefectGateway.Audit");

    public ValueTask WriteAsync(AuditEvent e, CancellationToken cancellationToken = default)
    {
        Log(_logger, e.Decision, e.UserId ?? "-", e.ApiKeyId ?? "-", e.WorkspaceId, e.Method, e.Path,
            e.RouteName ?? "-", e.StatusCode, (long)e.Duration.TotalMilliseconds);
        return ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "{Decision} user={UserId} key={ApiKeyId} workspace={WorkspaceId} {Method} {Path} route={RouteName} status={StatusCode} durationMs={DurationMs}")]
    private static partial void Log(ILogger logger, AuditDecision decision, string userId, string apiKeyId,
        string workspaceId, string method, string path, string routeName, int statusCode, long durationMs);
}
