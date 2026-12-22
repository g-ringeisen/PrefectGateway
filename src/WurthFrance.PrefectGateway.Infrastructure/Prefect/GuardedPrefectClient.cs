using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WurthFrance.PrefectGateway.Core.Auditing;
using WurthFrance.PrefectGateway.Core.Guard;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.Infrastructure.Prefect;

/// <summary>Réponse de Prefect (ou refus de la gateway) à un appel fait au nom d'un utilisateur.</summary>
/// <param name="StatusCode">Statut HTTP, ex. 200, 403, 404.</param>
/// <param name="Body">Corps JSON (format Prefect ; <c>{"detail": "..."}</c> en cas d'erreur).</param>
public sealed record PrefectResponse(int StatusCode, byte[] Body)
{
    public bool IsSuccess => StatusCode is >= 200 and < 300;
}

/// <summary>
/// Appelle l'API Prefect d'un workspace au nom d'un utilisateur, en mémoire (sans repasser par HTTP
/// côté gateway). Chaque appel passe par la même garde que le proxy YARP
/// (<see cref="PrefectRequestGuard"/>) et est audité de la même façon.
/// Utilisé par l'interface web ; le client Python, lui, passe par le proxy.
/// </summary>
public sealed class GuardedPrefectClient(
    PrefectRequestGuard guard,
    IHttpClientFactory httpClientFactory,
    IAuditSink audit,
    TimeProvider timeProvider,
    ILogger<GuardedPrefectClient> logger)
{
    public const string HttpClientName = "PrefectUser";

    public async Task<PrefectResponse> SendAsync(
        GatewayUser user, string workspaceId, HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var originalBody = body is null ? [] : JsonSerializer.SerializeToUtf8Bytes(body);

        var request = new GuardRequest(user, workspaceId, method.Method, path, _ => Task.FromResult(originalBody));
        var decision = await guard.CheckAsync(request, cancellationToken);

        var (response, auditDecision) = decision switch
        {
            GuardDecision.Denied denied => (Error(denied.StatusCode, denied.Detail), denied.Audit),
            GuardDecision.Allowed allowed => await ForwardAsync(allowed, method, allowed.Body ?? originalBody, body is not null, cancellationToken),
            _ => throw new InvalidOperationException("Décision de garde inconnue."),
        };

        await audit.WriteAsync(new AuditEvent(
            timeProvider.GetUtcNow(),
            user.Id,
            ApiKeyId: null,
            workspaceId,
            method.Method,
            path,
            decision.RouteName,
            auditDecision,
            response.StatusCode,
            Stopwatch.GetElapsedTime(started)), cancellationToken);

        return response;
    }

    /// <summary>Envoie la requête autorisée à Prefect, puis vérifie la réponse si la garde l'a demandé.</summary>
    private async Task<(PrefectResponse, AuditDecision)> ForwardAsync(
        GuardDecision.Allowed allowed, HttpMethod method, byte[] body, bool hasBody, CancellationToken cancellationToken)
    {
        var workspace = allowed.Workspace;
        using var message = new HttpRequestMessage(method, new Uri(workspace.ApiBaseUrl.AbsoluteUri + allowed.EncodedPath));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        foreach (var (name, value) in allowed.Headers)
            message.Headers.Add(name, value);
        if (hasBody)
        {
            message.Content = new ByteArrayContent(body);
            message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        if (!string.IsNullOrEmpty(workspace.AuthString))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(workspace.AuthString)));
        }

        int status;
        byte[] responseBody;
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(message, cancellationToken);
            status = (int)response.StatusCode;
            responseBody = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Échec de l'appel à Prefect (workspace {WorkspaceId})", workspace.Id);
            return (Error(502, "Prefect server unavailable."), AuditDecision.UpstreamError);
        }

        // Un 401 de Prefect signifie que l'auth string configurée est fausse : erreur de la gateway.
        if (status == (int)HttpStatusCode.Unauthorized)
        {
            logger.LogError("Prefect a refusé l'auth string du workspace {WorkspaceId} (401). Vérifier la configuration.", workspace.Id);
            return (Error(502, "PrefectGateway could not authenticate to the Prefect server."), AuditDecision.UpstreamError);
        }

        if (allowed.CheckResponse is { } check && status is >= 200 and < 300)
        {
            switch (await check(responseBody, cancellationToken))
            {
                case ResponseVerdict.Deny:
                    return (Error(404, allowed.NotFoundDetail), AuditDecision.DeniedScope);
                case ResponseVerdict.Unavailable:
                    return (Error(502, "PrefectGateway could not verify access to this object."), AuditDecision.UpstreamError);
            }
        }

        return (new PrefectResponse(status, responseBody), AuditDecision.Forwarded);
    }

    private static PrefectResponse Error(int statusCode, string detail) =>
        new(statusCode, JsonSerializer.SerializeToUtf8Bytes(new { detail }));
}
