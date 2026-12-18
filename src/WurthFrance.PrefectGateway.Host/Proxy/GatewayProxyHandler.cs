using System.Diagnostics;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Filtering;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Routing;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Host.Authentication;
using WurthFrance.PrefectGateway.Host.Http;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;
using Yarp.ReverseProxy.Forwarder;

namespace WurthFrance.PrefectGateway.Host.Proxy;

/// <summary>
/// Pipeline d'une requête <c>/api/workspaces/{workspace}/{path}</c> :
/// utilisateur → workspace → catalogue → portée → (réécriture | vérification) → transfert → audit.
/// Chaque étape refuse par défaut.
/// </summary>
public sealed class GatewayProxyHandler(
    IWorkspaceStore workspaces,
    IAccessPolicy accessPolicy,
    IFlowRunOwnership flowRunOwnership,
    RouteCatalog catalog,
    IHttpForwarder forwarder,
    PrefectHttpInvoker invoker,
    IAuditSink audit,
    TimeProvider timeProvider,
    ILogger<GatewayProxyHandler> logger)
{
    /// <summary>Taille maximale d'un corps de filtre (lu en mémoire pour être réécrit).</summary>
    public const int MaxFilterBodyBytes = 1024 * 1024;

    /// <summary>Nombre maximal de flow runs dans un logs/filter.</summary>
    public const int MaxLogFlowRuns = 200;

    private static readonly ForwarderRequestConfig RequestConfig = new() { ActivityTimeout = TimeSpan.FromSeconds(100) };

    public async Task HandleAsync(HttpContext context, string workspace, string? path)
    {
        var started = Stopwatch.GetTimestamp();
        var user = GatewayUser.FromPrincipal(context.User);
        var state = new RequestState();

        AuditDecision decision;
        try
        {
            decision = await ProcessAsync(context, user, workspace, path, state);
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
            state.RouteName,
            decision,
            context.Response.StatusCode,
            Stopwatch.GetElapsedTime(started)));
    }

    private async Task<AuditDecision> ProcessAsync(
        HttpContext context, GatewayUser? user, string workspaceId, string? path, RequestState state)
    {
        if (user is null)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status401Unauthorized, "Authentication required.");
            return AuditDecision.DeniedUnauthenticated;
        }

        // Workspace inconnu ou sans aucun droit : même réponse, pour ne pas révéler son existence.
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

        var rule = match.Rule!;
        state.RouteName = rule.Name;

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

        PrefectRequestTransformer transformer;
        try
        {
            var prepared = await PrepareAsync(context, user, workspace, match, rule);
            if (prepared.Denied is { } denied)
                return denied;
            transformer = prepared.Transformer!;
        }
        catch (FilterRejectedException ex)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status422UnprocessableEntity, ex.Detail);
            return AuditDecision.DeniedRequest;
        }
        catch (PrefectAdminException ex)
        {
            logger.LogWarning(ex, "Résolution des droits impossible (workspace {WorkspaceId})", workspace.Id);
            await PrefectErrors.WriteAsync(context, StatusCodes.Status502BadGateway, "PrefectGateway could not resolve access rights.");
            return AuditDecision.UpstreamError;
        }

        var error = await forwarder.SendAsync(context, workspace.ApiBaseUrl.AbsoluteUri, invoker, RequestConfig, transformer);

        if (error != ForwarderError.None)
        {
            var exception = context.GetForwarderErrorFeature()?.Exception;
            logger.LogWarning(exception, "Échec du transfert vers Prefect (workspace {WorkspaceId}) : {Error}", workspace.Id, error);
            await PrefectErrors.WriteAsync(context, StatusCodes.Status502BadGateway, "Prefect server unavailable.");
            return AuditDecision.UpstreamError;
        }

        return transformer.Verdict switch
        {
            ResponseVerdict.Deny => AuditDecision.DeniedScope,
            ResponseVerdict.Unavailable => AuditDecision.UpstreamError,
            _ when context.Response.StatusCode == StatusCodes.Status502BadGateway => AuditDecision.UpstreamError,
            _ => AuditDecision.Forwarded,
        };
    }

    /// <summary>Applique la règle de la route : réécrit la requête, la vérifie, ou prépare l'inspection de la réponse.</summary>
    private async Task<Prepared> PrepareAsync(
        HttpContext context, GatewayUser user, PrefectWorkspace workspace, RouteMatchResult match, RouteRule rule)
    {
        var ct = context.RequestAborted;
        var path = match.EncodedPath!;

        if (rule.Handling == RouteHandling.Passthrough)
            return Forward(new PrefectRequestTransformer(workspace, path, logger));

        // Toute route métier dépend de la portée de l'utilisateur.
        var scope = await accessPolicy.GetScopeAsync(user, workspace, ct);

        switch (rule.Handling)
        {
            case RouteHandling.ScopedList:
            {
                var body = await ReadBodyAsync(context);
                ReplaceBody(context, PrefectFilterRewriter.RestrictToDeployments(body, scope.ViewableDeployments));
                return Forward(new PrefectRequestTransformer(workspace, path, logger, forwardQueryString: false));
            }

            case RouteHandling.ScopedLogs:
            {
                var body = await ReadBodyAsync(context);
                var requested = PrefectFilterRewriter.ReadRequiredLogFlowRunIds(body, MaxLogFlowRuns);
                var allowed = await flowRunOwnership.FilterByDeploymentsAsync(workspace, requested, scope.ViewableDeployments, ct);
                ReplaceBody(context, PrefectFilterRewriter.RestrictLogsToFlowRuns(body, allowed));
                return Forward(new PrefectRequestTransformer(workspace, path, logger, forwardQueryString: false));
            }

            case RouteHandling.PathDeployment:
                return scope.ViewableDeployments.Contains(PathId(match))
                    ? Forward(new PrefectRequestTransformer(workspace, path, logger))
                    : await DenyAsync(context, rule);

            case RouteHandling.PathFlow:
                return scope.ViewableFlows.Contains(PathId(match))
                    ? Forward(new PrefectRequestTransformer(workspace, path, logger))
                    : await DenyAsync(context, rule);

            case RouteHandling.PathFlowRun:
            {
                var runId = PathId(match);
                var owned = await flowRunOwnership.FilterByDeploymentsAsync(workspace, [runId], scope.ViewableDeployments, ct);
                return owned.Contains(runId)
                    ? Forward(new PrefectRequestTransformer(workspace, path, logger))
                    : await DenyAsync(context, rule);
            }

            case RouteHandling.ResponseDeployment:
                return Inspect(workspace, path, rule, (body, _) =>
                    Verdict(PrefectFilterRewriter.ReadGuidProperty(body, "id") is { } id && scope.ViewableDeployments.Contains(id)));

            case RouteHandling.ResponseFlow:
                return Inspect(workspace, path, rule, (body, _) =>
                    Verdict(PrefectFilterRewriter.ReadGuidProperty(body, "id") is { } id && scope.ViewableFlows.Contains(id)));

            case RouteHandling.ResponseFlowRun:
                return Inspect(workspace, path, rule, (body, _) =>
                    Verdict(PrefectFilterRewriter.ReadGuidProperty(body, "deployment_id") is { } id && scope.ViewableDeployments.Contains(id)));

            case RouteHandling.ResponseOwnedByFlowRun:
                return Inspect(workspace, path, rule, async (body, token) =>
                {
                    if (PrefectFilterRewriter.ReadGuidProperty(body, "flow_run_id") is not { } runId)
                        return ResponseVerdict.Deny;
                    try
                    {
                        var owned = await flowRunOwnership.FilterByDeploymentsAsync(workspace, [runId], scope.ViewableDeployments, token);
                        return owned.Contains(runId) ? ResponseVerdict.Allow : ResponseVerdict.Deny;
                    }
                    catch (PrefectAdminException ex)
                    {
                        logger.LogWarning(ex, "Vérification de portée impossible (workspace {WorkspaceId})", workspace.Id);
                        return ResponseVerdict.Unavailable;
                    }
                });

            case RouteHandling.RunDeployment:
            {
                var deploymentId = PathId(match);
                if (!scope.ViewableDeployments.Contains(deploymentId))
                    return await DenyAsync(context, rule);
                if (!scope.RunnableDeployments.Contains(deploymentId))
                    return await ForbidAsync(context, "You are not allowed to run this deployment.");

                var body = await ReadBodyAsync(context);
                ReplaceBody(context, PrefectActionRewriter.RewriteCreateFlowRun(body, user.Id));
                return Forward(new PrefectRequestTransformer(workspace, path, logger, forwardQueryString: false));
            }

            case RouteHandling.CancelFlowRun:
            {
                var runId = PathId(match);
                var cancellable = await flowRunOwnership.FilterByDeploymentsAsync(workspace, [runId], scope.CancellableDeployments, ct);
                if (!cancellable.Contains(runId))
                {
                    // Visible mais pas annulable : 403 ; invisible : même 404 qu'un run inexistant.
                    var visible = await flowRunOwnership.FilterByDeploymentsAsync(workspace, [runId], scope.ViewableDeployments, ct);
                    return visible.Contains(runId)
                        ? await ForbidAsync(context, "You are not allowed to cancel this flow run.")
                        : await DenyAsync(context, rule);
                }

                var body = await ReadBodyAsync(context);
                ReplaceBody(context, PrefectActionRewriter.RewriteCancelFlowRun(body, runId));
                return Forward(new PrefectRequestTransformer(workspace, path, logger, forwardQueryString: false));
            }

            default:
                // Nouveau type de règle sans traitement : on refuse plutôt que de transférer.
                logger.LogError("Route {Route} : traitement {Handling} non implémenté.", rule.Name, rule.Handling);
                await PrefectErrors.WriteAsync(context, StatusCodes.Status403Forbidden,
                    "This Prefect API route is not exposed by PrefectGateway.");
                return new Prepared(null, AuditDecision.DeniedRoute);
        }
    }

    private Prepared Inspect(PrefectWorkspace workspace, string path, RouteRule rule, ResponseInspector inspector) =>
        Forward(new PrefectRequestTransformer(workspace, path, logger, inspector: SafeInspector(inspector), notFoundDetail: rule.NotFoundDetail));

    /// <summary>Une réponse illisible (JSON inattendu) est refusée, jamais renvoyée telle quelle.</summary>
    private static ResponseInspector SafeInspector(ResponseInspector inspector) => async (body, ct) =>
    {
        try
        {
            return await inspector(body, ct);
        }
        catch (FilterRejectedException)
        {
            return ResponseVerdict.Deny;
        }
    };

    private static ValueTask<ResponseVerdict> Verdict(bool allowed) =>
        ValueTask.FromResult(allowed ? ResponseVerdict.Allow : ResponseVerdict.Deny);

    private static Prepared Forward(PrefectRequestTransformer transformer) => new(transformer, null);

    private static async Task<Prepared> DenyAsync(HttpContext context, RouteRule rule)
    {
        await PrefectErrors.WriteAsync(context, StatusCodes.Status404NotFound, rule.NotFoundDetail);
        return new Prepared(null, AuditDecision.DeniedScope);
    }

    private static async Task<Prepared> ForbidAsync(HttpContext context, string detail)
    {
        await PrefectErrors.WriteAsync(context, StatusCodes.Status403Forbidden, detail);
        return new Prepared(null, AuditDecision.DeniedAction);
    }

    private static Guid PathId(RouteMatchResult match) =>
        Guid.ParseExact(match.Values!["id"], "D"); // contrainte {id:uuid} déjà vérifiée par le catalogue

    private static async Task<byte[]> ReadBodyAsync(HttpContext context)
    {
        if (context.Request.ContentLength > MaxFilterBodyBytes)
            throw new FilterRejectedException($"Request body is limited to {MaxFilterBodyBytes} bytes.");

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
        {
            if (buffer.Length + read > MaxFilterBodyBytes)
                throw new FilterRejectedException($"Request body is limited to {MaxFilterBodyBytes} bytes.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>Remplace le corps de la requête par sa version réécrite ; YARP transmettra celle-ci.</summary>
    private static void ReplaceBody(HttpContext context, byte[] body)
    {
        context.Request.Body = new MemoryStream(body, writable: false);
        context.Request.ContentLength = body.Length;
        context.Request.ContentType = "application/json";
        context.Request.Headers.Remove("Transfer-Encoding");
        context.Request.Headers.Remove("Content-Encoding");
    }

    private sealed record Prepared(PrefectRequestTransformer? Transformer, AuditDecision? Denied);

    private sealed class RequestState
    {
        public string? RouteName { get; set; }
    }
}
