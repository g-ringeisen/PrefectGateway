using System.Diagnostics;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Filtering;
using WurthFrance.PrefectGateway.Core.Guard;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Host.Authentication;
using WurthFrance.PrefectGateway.Host.Http;
using Yarp.ReverseProxy.Forwarder;

namespace WurthFrance.PrefectGateway.Host.Proxy;

/// <summary>
/// Entrée HTTP de l'API compatible Prefect (<c>/api/workspaces/{workspace}/{path}</c>), utilisée par le
/// client Python : contrôles propres à HTTP → garde (<see cref="PrefectRequestGuard"/>) → transfert YARP → audit.
/// Toute la décision d'accès est dans la garde, partagée avec l'interface web.
/// </summary>
public sealed class GatewayProxyHandler(
    PrefectRequestGuard guard,
    IHttpForwarder forwarder,
    PrefectHttpInvoker invoker,
    IAuditSink audit,
    TimeProvider timeProvider,
    ILogger<GatewayProxyHandler> logger)
{
    /// <summary>Taille maximale d'un corps de filtre (lu en mémoire pour être réécrit).</summary>
    public const int MaxFilterBodyBytes = 1024 * 1024;

    private static readonly ForwarderRequestConfig RequestConfig = new() { ActivityTimeout = TimeSpan.FromSeconds(100) };

    public async Task HandleAsync(HttpContext context, string workspace, string? path)
    {
        var started = Stopwatch.GetTimestamp();
        var user = GatewayUser.FromPrincipal(context.User);
        string? routeName = null;

        AuditDecision decision;
        try
        {
            (decision, routeName) = await ProcessAsync(context, user, workspace, path);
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

    private async Task<(AuditDecision Decision, string? RouteName)> ProcessAsync(
        HttpContext context, GatewayUser? user, string workspaceId, string? path)
    {
        // --- Contrôles propres au transport HTTP ---
        if (user is null)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status401Unauthorized, "Authentication required.");
            return (AuditDecision.DeniedUnauthenticated, null);
        }

        // Aucune route du catalogue n'accepte encore de WebSocket.
        if (context.WebSockets.IsWebSocketRequest)
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status403Forbidden, "WebSocket not allowed on this route.");
            return (AuditDecision.DeniedRoute, null);
        }

        if (!AuthenticationSetup.PassesCsrfCheck(context))
        {
            await PrefectErrors.WriteAsync(context, StatusCodes.Status403Forbidden,
                $"Missing {AuthenticationSetup.CsrfHeaderName} header.");
            return (AuditDecision.DeniedRoute, null);
        }

        // --- Décision d'accès : la garde partagée ---
        var request = new GuardRequest(user, workspaceId, context.Request.Method, path, ct => ReadBodyAsync(context, ct));
        var decision = await guard.CheckAsync(request, context.RequestAborted);

        if (decision is GuardDecision.Denied denied)
        {
            await PrefectErrors.WriteAsync(context, denied.StatusCode, denied.Detail);
            return (denied.Audit, denied.RouteName);
        }

        var allowed = (GuardDecision.Allowed)decision;
        if (allowed.Body is { } body)
            ReplaceBody(context, body);

        // --- Transfert vers Prefect ---
        var transformer = new PrefectRequestTransformer(
            allowed.Workspace, allowed.EncodedPath, logger, allowed.ForwardQueryString, allowed.CheckResponse, allowed.NotFoundDetail, allowed.Headers);
        var error = await forwarder.SendAsync(context, allowed.Workspace.ApiBaseUrl.AbsoluteUri, invoker, RequestConfig, transformer);

        if (error != ForwarderError.None)
        {
            var exception = context.GetForwarderErrorFeature()?.Exception;
            logger.LogWarning(exception, "Échec du transfert vers Prefect (workspace {WorkspaceId}) : {Error}", allowed.Workspace.Id, error);
            await PrefectErrors.WriteAsync(context, StatusCodes.Status502BadGateway, "Prefect server unavailable.");
            return (AuditDecision.UpstreamError, allowed.RouteName);
        }

        var result = transformer.Verdict switch
        {
            ResponseVerdict.Deny => AuditDecision.DeniedScope,
            ResponseVerdict.Unavailable => AuditDecision.UpstreamError,
            _ when context.Response.StatusCode == StatusCodes.Status502BadGateway => AuditDecision.UpstreamError,
            _ => AuditDecision.Forwarded,
        };
        return (result, allowed.RouteName);
    }

    private static async Task<byte[]> ReadBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength > MaxFilterBodyBytes)
            throw new FilterRejectedException($"Request body is limited to {MaxFilterBodyBytes} bytes.");

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, cancellationToken)) > 0)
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
}
