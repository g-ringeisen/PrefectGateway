using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Host.Authentication;
using WurthFrance.PrefectGateway.Host.Http;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;
using WurthFrance.PrefectGateway.Infrastructure.Uploads;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.Host.Uploads;

/// <summary>
/// Envoi d'un fichier pour un paramètre de lancement (champ « fichier » de la fenêtre de lancement).
///
/// POST /gateway/uploads/{workspace}/{deploymentId}/{parameter}, corps = contenu brut du fichier,
/// en-tête X-File-Name = nom du fichier encodé (encodeURIComponent). Réponse 201 : { id, fileName, size }.
///
/// Le fichier passe par HTTP et non par la connexion temps réel de Blazor : pas de limite de taille de message,
/// écriture en flux, progression côté navigateur. Il n'est accepté que si l'utilisateur peut lancer le
/// déploiement et que ce paramètre attend un fichier (x-upload) : le point d'entrée ne sert pas de dépôt libre.
/// </summary>
public static class UploadEndpoints
{
    public const string FileNameHeader = "X-File-Name";
    private const string RouteName = "gateway.upload";

    public static void MapUploadEndpoints(this RouteGroupBuilder gateway) =>
        gateway.MapPost("/uploads/{workspace}/{deploymentId:guid}/{parameter}", UploadAsync)
            .RequireAuthorization()
            .DisableAntiforgery(); // protection CSRF par l'en-tête X-PrefectGateway-Request, comme le proxy

    private static async Task UploadAsync(
        HttpContext context, string workspace, Guid deploymentId, string parameter,
        IWorkspaceStore workspaces, IAccessPolicy policy, GuardedPrefectClient prefect,
        UploadStorage storage, IAuditSink audit, TimeProvider time, ILoggerFactory loggers)
    {
        var started = Stopwatch.GetTimestamp();
        var user = GatewayUser.FromPrincipal(context.User);
        var (status, detail, decision) = await HandleAsync();

        await audit.WriteAsync(new AuditEvent(
            time.GetUtcNow(), user?.Id, context.User.FindFirst(GatewayClaimTypes.ApiKeyId)?.Value, workspace,
            context.Request.Method, context.Request.Path, RouteName, decision, status,
            Stopwatch.GetElapsedTime(started)), context.RequestAborted);

        if (status != StatusCodes.Status201Created)
            await PrefectErrors.WriteAsync(context, status, detail!);

        async Task<(int Status, string? Detail, AuditDecision Decision)> HandleAsync()
        {
            if (user is null)
                return (401, "Authentication required.", AuditDecision.DeniedUnauthenticated);
            if (!AuthenticationSetup.PassesCsrfCheck(context))
                return (403, "Missing request header.", AuditDecision.DeniedRequest);

            var ct = context.RequestAborted;
            var ws = await workspaces.FindAsync(workspace, ct);
            if (ws is null || !await policy.CanAccessWorkspaceAsync(user, ws, ct))
                return (404, "Workspace not found.", AuditDecision.DeniedWorkspace);
            if (storage.GetSettings(workspace) is not { } settings)
                return (404, "L'envoi de fichiers n'est pas configuré pour ce workspace.", AuditDecision.DeniedRoute);

            AccessScope scope;
            try
            {
                scope = await policy.GetScopeAsync(user, ws, ct);
            }
            catch (PrefectAdminException)
            {
                return (502, "PrefectGateway could not resolve access rights.", AuditDecision.UpstreamError);
            }
            if (!scope.CanView(deploymentId))
                return (404, "Deployment not found.", AuditDecision.DeniedScope);
            if (!scope.RunnableDeployments.Contains(deploymentId))
                return (403, "Vous ne pouvez pas lancer ce déploiement.", AuditDecision.DeniedAction);

            // Le paramètre doit attendre un fichier, d'après le schéma du déploiement (lu au nom de l'utilisateur).
            var response = await prefect.SendAsync(user, workspace, HttpMethod.Get, $"deployments/{deploymentId}", null, ct);
            if (!response.IsSuccess)
                return (response.StatusCode == 404 ? 404 : 502, "Deployment not found.", AuditDecision.UpstreamError);
            var schema = JsonNode.Parse(response.Body)?["parameter_openapi_schema"] as JsonObject;
            var field = ParameterSchema.CreateFields(schema, null, TimeZoneInfo.Utc)
                .FirstOrDefault(f => f.Name == parameter && f.Kind == FieldKind.Upload && !f.ReadOnly);
            if (field is null)
                return (400, "Ce paramètre n'attend pas de fichier.", AuditDecision.DeniedRequest);
            if (!settings.Supports(field.UploadTarget))
                return (400, field.UploadTarget == UploadTarget.Url
                    ? "Ce workspace ne publie pas les fichiers par URL (Uploads:BaseUrl)."
                    : "Ce workspace ne partage pas les fichiers par chemin (Uploads:FlowRoot).", AuditDecision.DeniedRequest);

            var fileName = Uri.UnescapeDataString(context.Request.Headers[FileNameHeader].ToString());
            if (string.IsNullOrWhiteSpace(fileName))
                return (400, $"En-tête {FileNameHeader} manquant.", AuditDecision.DeniedRequest);
            if (!field.Accepts(fileName))
                return (415, $"Type de fichier refusé (attendu : {string.Join(", ", field.Accept)}).", AuditDecision.DeniedRequest);

            var maxBytes = field.MaxSizeMb is { } mb ? Math.Min(settings.MaxBytes, mb * 1024L * 1024) : settings.MaxBytes;
            if (context.Request.ContentLength > maxBytes)
                return (413, TooLarge(maxBytes), AuditDecision.DeniedRequest);
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = maxBytes + 1; // le dépassement est détecté par l'écriture, message plus clair

            UploadedFile file;
            try
            {
                file = await storage.SaveAsync(user.Id, workspace, deploymentId, parameter, fileName, context.Request.Body, maxBytes, ct);
            }
            catch (UploadTooLargeException)
            {
                return (413, TooLarge(maxBytes), AuditDecision.DeniedRequest);
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return (413, TooLarge(maxBytes), AuditDecision.DeniedRequest);
            }

            loggers.CreateLogger("PrefectGateway.Audit").LogInformation(
                "Upload user={UserId} workspace={WorkspaceId} deployment={DeploymentId} parameter={Parameter} file={FileName} size={Size} path={RelativePath}",
                user.Id, workspace, deploymentId, parameter, file.FileName, file.Size, file.RelativePath);

            context.Response.StatusCode = StatusCodes.Status201Created;
            await context.Response.WriteAsJsonAsync(new { id = file.Id, fileName = file.FileName, size = file.Size }, ct);
            return (201, null, AuditDecision.Forwarded);
        }
    }

    private static string TooLarge(long maxBytes) =>
        $"Le fichier dépasse la taille maximale ({maxBytes / (1024 * 1024)} Mo).";
}

/// <summary>Supprime régulièrement les fichiers abandonnés et ceux dont la durée de conservation est passée.</summary>
public sealed class UploadCleanupService(UploadStorage storage, ILogger<UploadCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                storage.Cleanup();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Échec du nettoyage des fichiers envoyés");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
