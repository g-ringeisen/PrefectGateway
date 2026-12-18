using System.Diagnostics;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Routing;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Host.Authentication;
using WurthFrance.PrefectGateway.Host.Http;
using Yarp.ReverseProxy.Forwarder;

namespace WurthFrance.PrefectGateway.Host.Proxy;

/// <summary>
/// Pipeline d'une requête <c>/api/workspaces/{workspace}/{path}</c> :
/// utilisateur → workspace → catalogue → transfert → audit.
/// Chaque étape refuse par défaut.
/// </summary>
public sealed class GatewayProxyHandler(
    IWorkspaceStore workspaces,
    IAccessPolicy accessPolicy,
    RouteCatalog catalog,
    IHttpForwarder forwarder,
    PrefectHttpInvoker invoker,
    IAuditSink audit,
    TimeProvider timeProvider,
    ILogger<GatewayProxyHandler> logger)
{
    private static readonly ForwarderRequestConfig RequestConfig = new() { ActivityTimeout = TimeSpan.FromSeconds(100) };

    public async Task HandleAsync(HttpContext context, string workspace, string? path)
    {
        var started = Stopwatch.GetTimestamp();
        var user = GatewayUser.FromPrincipal(context.User);
        string? routeName = null;

        AuditDecision decision;
        try
        {
            decision = await ProcessAsync(context, user, workspace, path, name => routeName = name);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            decision = AuditDecision.UpstreamError;
        }

        await audit.WriteAsync(new AuditEvent(
            timeProvider.GetUtcNow(),
            user?.Id,
            context.User.FindFirst(GatewayClaimTypes.ApiKeyId)?.Value,
            workspace,
            context.Request.Method,
            path ?? "",
            routeName,
            decision,
            context.Response.StatusCode,
            Stopwatch.GetElapsedTime(started)));
    }

    private async Task<AuditDecision> ProcessAsync(
        HttpContext context, GatewayUser? user, string workspaceId, string? path, Action<string> setRouteName)
    {
        if (user is null)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status401Unauthorized, "Authentication required.");
            return AuditDecision.DeniedUnauthenticated;
        }

        // Workspace inconnu ou non autorisé : même réponse, pour ne pas révéler son existence.
        var workspace = await workspaces.FindAsync(workspaceId, context.RequestAborted);
        if (workspace is null || !await accessPolicy.CanAccessWorkspaceAsync(user, workspace, context.RequestAborted))
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status404NotFound, "Workspace not found.");
            return AuditDecision.DeniedWorkspace;
        }

        var match = catalog.Match(context.Request.Method, path);
        if (match.Status == RouteMatchStatus.InvalidPath)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status400BadRequest, "Invalid path.");
            return AuditDecision.DeniedRoute;
        }
        if (match.Status == RouteMatchStatus.NotExposed)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status403Forbidden,
                "This Prefect API route is not exposed by PrefectGateway.");
            return AuditDecision.DeniedRoute;
        }

        setRouteName(match.Rule!.Name);

        // Aucune route du catalogue n'accepte encore de WebSocket : une demande de upgrade
        // ne doit pas passer par une route HTTP autorisée.
        if (context.WebSockets.IsWebSocketRequest)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status403Forbidden, "WebSocket not allowed on this route.");
            return AuditDecision.DeniedRoute;
        }

        if (!AuthenticationSetup.PassesCsrfCheck(context))
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status403Forbidden,
                $"Missing {AuthenticationSetup.CsrfHeaderName} header.");
            return AuditDecision.DeniedRoute;
        }

        var transformer = new PrefectRequestTransformer(workspace, match.EncodedPath!, logger);
        var error = await forwarder.SendAsync(context, workspace.ApiBaseUrl.AbsoluteUri, invoker, RequestConfig, transformer);

        if (error != ForwarderError.None)
        {
            var exception = context.GetForwarderErrorFeature()?.Exception;
            logger.LogWarning(exception, "Échec du transfert vers Prefect (workspace {WorkspaceId}) : {Error}", workspace.Id, error);
            await PrefectErrors.WriteAsync(context, StatusCodes.Status502BadGateway, "Prefect server unavailable.");
            return AuditDecision.UpstreamError;
        }

        return context.Response.StatusCode == StatusCodes.Status502BadGateway
            ? AuditDecision.UpstreamError
            : AuditDecision.Forwarded;
    }
}
