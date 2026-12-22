using System.Net;
using Microsoft.Extensions.Logging;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Filtering;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Routing;
using WurthFrance.PrefectGateway.Core.Workspaces;
using static WurthFrance.PrefectGateway.Core.Guard.GuardDecision;

namespace WurthFrance.PrefectGateway.Core.Guard;

/// <summary>
/// La garde de la gateway : décide si une requête vers l'API Prefect est permise, et comment la
/// restreindre à la portée de l'utilisateur.
///
/// C'est le point de contrôle unique, utilisé par les deux entrées de la gateway :
/// - le proxy YARP (<c>/api/workspaces/{ws}/...</c>, client Python) ;
/// - l'interface web Blazor, qui appelle Prefect en mémoire sans repasser par HTTP.
///
/// Étapes, chacune refusant par défaut : workspace → catalogue des routes → portée → règle de la route.
/// </summary>
public sealed class PrefectRequestGuard(
    IWorkspaceStore workspaces,
    IAccessPolicy accessPolicy,
    IFlowRunOwnership flowRunOwnership,
    RouteCatalog catalog,
    ILogger<PrefectRequestGuard> logger)
{
    /// <summary>Nombre maximal de flow runs dans un logs/filter.</summary>
    public const int MaxLogFlowRuns = 200;

    public async Task<GuardDecision> CheckAsync(GuardRequest request, CancellationToken cancellationToken)
    {
        // Workspace inconnu ou sans aucun droit : même réponse, pour ne pas révéler son existence.
        var workspace = await workspaces.FindAsync(request.WorkspaceId, cancellationToken);
        if (workspace is null || !await accessPolicy.CanAccessWorkspaceAsync(request.User, workspace, cancellationToken))
            return new Denied((int)HttpStatusCode.NotFound, "Workspace not found.", AuditDecision.DeniedWorkspace);

        var match = catalog.Match(request.Method, request.Path);
        if (match.Status == RouteMatchStatus.InvalidPath)
            return new Denied((int)HttpStatusCode.BadRequest, "Invalid path.", AuditDecision.DeniedRoute);
        if (match.Status == RouteMatchStatus.NotExposed)
            return new Denied((int)HttpStatusCode.Forbidden, "This Prefect API route is not exposed by PrefectGateway.", AuditDecision.DeniedRoute);

        var rule = match.Rule!;
        try
        {
            return await ApplyRuleAsync(request, workspace, match, rule, cancellationToken);
        }
        catch (FilterRejectedException ex)
        {
            return new Denied((int)HttpStatusCode.UnprocessableEntity, ex.Detail, AuditDecision.DeniedRequest, rule.Name);
        }
        catch (PrefectAdminException ex)
        {
            logger.LogWarning(ex, "Résolution des droits impossible (workspace {WorkspaceId})", workspace.Id);
            return new Denied((int)HttpStatusCode.BadGateway, "PrefectGateway could not resolve access rights.", AuditDecision.UpstreamError, rule.Name);
        }
    }

    /// <summary>Applique la règle de la route : réécrit la requête, la vérifie, ou prépare la vérification de la réponse.</summary>
    private async Task<GuardDecision> ApplyRuleAsync(
        GuardRequest request, PrefectWorkspace workspace, RouteMatchResult match, RouteRule rule, CancellationToken ct)
    {
        var path = match.EncodedPath!;

        // Raccourcis lisibles pour les cas ci-dessous.
        Allowed Forward(byte[]? body = null, bool forwardQueryString = true) =>
            new(rule.Name, workspace, path, body, forwardQueryString, CheckResponse: null, rule.NotFoundDetail);
        Allowed ForwardAndCheck(ResponseInspector check) =>
            new(rule.Name, workspace, path, Body: null, ForwardQueryString: true, SafeInspector(check), rule.NotFoundDetail);
        Denied NotFound() =>
            new((int)HttpStatusCode.NotFound, rule.NotFoundDetail, AuditDecision.DeniedScope, rule.Name);
        Denied Forbidden(string detail) =>
            new((int)HttpStatusCode.Forbidden, detail, AuditDecision.DeniedAction, rule.Name);

        if (rule.Handling == RouteHandling.Passthrough)
            return Forward();

        // Toute route métier dépend de la portée de l'utilisateur.
        var scope = await accessPolicy.GetScopeAsync(request.User, workspace, ct);

        switch (rule.Handling)
        {
            case RouteHandling.ScopedList:
            {
                var body = await request.ReadBody(ct);
                return Forward(PrefectFilterRewriter.RestrictToDeployments(body, scope.ViewableDeployments), forwardQueryString: false);
            }

            case RouteHandling.ScopedLogs:
            {
                var body = await request.ReadBody(ct);
                var requested = PrefectFilterRewriter.ReadRequiredLogFlowRunIds(body, MaxLogFlowRuns);
                var allowed = await flowRunOwnership.FilterByDeploymentsAsync(workspace, requested, scope.ViewableDeployments, ct);
                return Forward(PrefectFilterRewriter.RestrictLogsToFlowRuns(body, allowed), forwardQueryString: false);
            }

            case RouteHandling.PathDeployment:
                return scope.ViewableDeployments.Contains(PathId(match)) ? Forward() : NotFound();

            case RouteHandling.PathFlow:
                return scope.ViewableFlows.Contains(PathId(match)) ? Forward() : NotFound();

            case RouteHandling.PathFlowRun:
            {
                var runId = PathId(match);
                var owned = await flowRunOwnership.FilterByDeploymentsAsync(workspace, [runId], scope.ViewableDeployments, ct);
                return owned.Contains(runId) ? Forward() : NotFound();
            }

            case RouteHandling.ResponseDeployment:
                return ForwardAndCheck((body, _) =>
                    Verdict(PrefectFilterRewriter.ReadGuidProperty(body, "id") is { } id && scope.ViewableDeployments.Contains(id)));

            case RouteHandling.ResponseFlow:
                return ForwardAndCheck((body, _) =>
                    Verdict(PrefectFilterRewriter.ReadGuidProperty(body, "id") is { } id && scope.ViewableFlows.Contains(id)));

            case RouteHandling.ResponseFlowRun:
                return ForwardAndCheck((body, _) =>
                    Verdict(PrefectFilterRewriter.ReadGuidProperty(body, "deployment_id") is { } id && scope.ViewableDeployments.Contains(id)));

            case RouteHandling.ResponseOwnedByFlowRun:
                return ForwardAndCheck(async (body, token) =>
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
                    return NotFound();
                if (!scope.RunnableDeployments.Contains(deploymentId))
                    return Forbidden("You are not allowed to run this deployment.");

                var body = await request.ReadBody(ct);
                return Forward(PrefectActionRewriter.RewriteCreateFlowRun(body), forwardQueryString: false) with
                {
                    Headers = PrefectCreator.HeadersFor(request.User.Id),
                };
            }

            case RouteHandling.PauseDeployment:
            {
                // Mettre en pause arrête les runs planifiés pour tout le monde : même droit que lancer.
                var deploymentId = PathId(match);
                if (!scope.ViewableDeployments.Contains(deploymentId))
                    return NotFound();
                if (!scope.RunnableDeployments.Contains(deploymentId))
                    return Forbidden("You are not allowed to pause or resume this deployment.");
                return Forward(body: [], forwardQueryString: false);
            }

            case RouteHandling.SetFlowRunState:
            {
                var runId = PathId(match);
                var run = await flowRunOwnership.FindAsync(workspace, runId, ct);
                // Invisible, sans déploiement ou inexistant : même 404.
                if (run?.DeploymentId is not { } deploymentId || !scope.ViewableDeployments.Contains(deploymentId))
                    return NotFound();

                var change = PrefectActionRewriter.RewriteSetFlowRunState(await request.ReadBody(ct), runId, request.User.Id);
                var (allowed, refusal) = change.Kind switch
                {
                    FlowRunStateChange.Cancel => (scope.CancellableDeployments, "You are not allowed to cancel this flow run."),
                    FlowRunStateChange.Retry => (scope.RunnableDeployments, "You are not allowed to retry this flow run."),
                    _ => (scope.StateChangeableDeployments, "You are not allowed to change the state of this flow run."),
                };
                if (!allowed.Contains(deploymentId))
                    return Forbidden(refusal);

                // Retry et état forcé passent avec force=true : la garde vérifie elle-même que le run est terminé
                // (forcer un run en cours laisserait son infrastructure tourner).
                if (change.Kind != FlowRunStateChange.Cancel && !run.IsFinal)
                    return new Denied((int)HttpStatusCode.Conflict, "Only a finished flow run can be retried or have its state changed.",
                        AuditDecision.DeniedRequest, rule.Name);

                return Forward(change.Body, forwardQueryString: false);
            }

            default:
                // Nouveau type de règle sans traitement : on refuse plutôt que de transférer.
                logger.LogError("Route {Route} : traitement {Handling} non implémenté.", rule.Name, rule.Handling);
                return new Denied((int)HttpStatusCode.Forbidden, "This Prefect API route is not exposed by PrefectGateway.", AuditDecision.DeniedRoute, rule.Name);
        }
    }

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

    private static Guid PathId(RouteMatchResult match) =>
        Guid.ParseExact(match.Values!["id"], "D"); // contrainte {id:uuid} déjà vérifiée par le catalogue
}
