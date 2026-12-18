
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Net.WebSockets;
using System.Text;
using WurthFrance.Web.PrefectGateway.Models;
using WurthFrance.Web.PrefectGateway.Services;

namespace WurthFrance.WebServices.Controllers;

[ApiController]
public class PrefectWebSocketGatewayController : ControllerBase
{
    private readonly IPrefectWorkspaceService _workspaceService;
    private readonly IGatewayAccountService _accountService;
    private readonly IPrefectApiPermissionService _rbacService;
    private readonly ILogger<PrefectWebSocketGatewayController> _logger;

    private bool _useRbac = false;

    public PrefectWebSocketGatewayController(
        IPrefectWorkspaceService workspaceService,
        IGatewayAccountService accountService,
        IPrefectApiPermissionService rbacService,
        ILogger<PrefectWebSocketGatewayController> logger)
    {
        _workspaceService = workspaceService;
        _accountService = accountService;
        _rbacService = rbacService;
        _logger = logger;
    }

    [HttpGet("/api/workspaces/{workspaceId}/events/in")]
    public Task EventsIn(Guid workspaceId) => ProxyWebSocketAsync(workspaceId, "events/in");

    [HttpGet("/api/workspaces/{workspaceId}/events/out")]
    public Task EventsOut(Guid workspaceId) => ProxyWebSocketAsync(workspaceId, "events/out");

    [HttpGet("/api/workspaces/{workspaceId}/logs/out")]
    public Task LogsOut(Guid workspaceId) => ProxyWebSocketAsync(workspaceId, "logs/out");

    private async Task ProxyWebSocketAsync(Guid workspaceId, string path)
    {
        // 1. Verifier qu'il s'agit bien d'une requête WebSocket
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            _logger.LogWarning("Requête non-WebSocket reçue pour le proxy WebSocket (workspaceId={WorkspaceId}, path={Path})", workspaceId, path);
            return;
        }

        // 2. Récupérer les informations du workspace
        IPrefectWorkspace? workspace = await _workspaceService.GetWorkspaceAsync(workspaceId, HttpContext.RequestAborted);
        if (workspace is null)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            _logger.LogWarning("Workspace introuvable (workspaceId={WorkspaceId}, path={Path})", workspaceId, path);
            return;
        }

        // 3. Récupérer les informations du compte
        IGatewayAccount? account = await _accountService.ResolveAccountAsync(HttpContext, HttpContext.RequestAborted);

        // 4. Vérifier les permissions (si RBAC activé)
        if (_useRbac)
        {
            if(account is null)
            {
                HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
                _logger.LogWarning("Utilisateur non authentifié (workspaceId={WorkspaceId}, path={Path})", workspaceId, path);
                return;
            }

            var effectivePermissions = await _rbacService.GetEffectivePermissionsAsync(
                account.Id, workspace.Id, HttpContext.RequestAborted);

            if (effectivePermissions is null)
            {
                HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                _logger.LogWarning("Utilisateur non autorisé (workspaceId={WorkspaceId}, accountId={AccountId}, path={Path})", workspaceId, account.Id, path);
                return;
            }

            // TODO RBAC: distinguer permission "events:write" (events/in) vs "logs:read" (logs/out) si besoin.
            // Pour l'instant, on considère que toute permission effective est suffisante pour accéder aux WebSockets. 
            // Le endpont events/out est utilisé par Prefect pour envoyer tous les événements, il faut sur-filtrer côté gateway pour ne récupérer que les événements autorisés.
        }

        // 5. Relayer la connexion WebSocket vers le Prefect API
        var targetUri = BuildTargetWebSocketUri(workspace.ApiBaseUrl, path, HttpContext.Request.QueryString.Value);

        using var targetSocket = new ClientWebSocket();
        ApplySecurityHeaders(targetSocket, workspace, account);

        foreach (var protocol in HttpContext.WebSockets.WebSocketRequestedProtocols)
        {
            targetSocket.Options.AddSubProtocol(protocol);
        }

        try
        {
            await targetSocket.ConnectAsync(targetUri, HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Impossible de se connecter au WebSocket Prefect cible ({TargetUri})", targetUri);
            HttpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
            return;
        }

        using var clientSocket = await HttpContext.WebSockets.AcceptWebSocketAsync(targetSocket.SubProtocol);

        var clientToTarget = PumpAsync(clientSocket, targetSocket, HttpContext.RequestAborted, "client->prefect");
        var targetToClient = PumpAsync(targetSocket, clientSocket, HttpContext.RequestAborted, "prefect->client");

        await Task.WhenAny(clientToTarget, targetToClient);
    }

    /**
     * Relaye les messages entre deux WebSockets (source et destination).
     * Lit les messages de la source et les envoie à la destination.
     * Gère la fermeture des sockets et les exceptions.
     */
    private async Task PumpAsync(WebSocket source, WebSocket destination, CancellationToken cancellationToken, string direction)
    {
        var buffer = new byte[8192];
        try
        {
            while (source.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                var result = await source.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (destination.State == WebSocketState.Open)
                    {
                        await destination.CloseAsync(
                            result.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                            result.CloseStatusDescription,
                            cancellationToken);
                    }
                    break;
                }

                await destination.SendAsync(
                    new ArraySegment<byte>(buffer, 0, result.Count),
                    result.MessageType,
                    result.EndOfMessage,
                    cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Fermeture normale liée à l'annulation de la requête
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Erreur pendant le relais WebSocket ({Direction})", direction);
        }
    }

    /**
     * Construit l'URI WebSocket cible à partir de l'URL de base de l'API Prefect, du chemin et de la query string.
     * Convertit le schéma HTTP/HTTPS en WS/WSS.
     */
    private static Uri BuildTargetWebSocketUri(string apiBaseUrl, string path, string? queryString)
    {
        var builder = new UriBuilder(apiBaseUrl.TrimEnd('/') + "/" + path.TrimStart('/'))
        {
            Scheme = new Uri(apiBaseUrl).Scheme == "https" ? "wss" : "ws"
        };

        if (!string.IsNullOrEmpty(queryString))
        {
            builder.Query = queryString.TrimStart('?');
        }

        return builder.Uri;
    }

    /**
     * Applique les en-têtes de sécurité (Authorization, X-Account-Id, X-Account-Name) à la requête WebSocket.
     */
    private static void ApplySecurityHeaders(ClientWebSocket socket, IPrefectWorkspace workspace, IGatewayAccount? account)
    {
        if (!string.IsNullOrWhiteSpace(workspace.ApiKey))
        {
            socket.Options.SetRequestHeader("Authorization", $"Bearer {workspace.ApiKey}");
        }
        else if (!string.IsNullOrWhiteSpace(workspace.AuthString))
        {
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(workspace.AuthString));
            socket.Options.SetRequestHeader("Authorization", $"Basic {encoded}");
        }

        if (account is not null)
        {
            socket.Options.SetRequestHeader("X-Account-Id", account.Id.ToString());
            socket.Options.SetRequestHeader("X-Account-Name", Convert.ToBase64String(Encoding.UTF8.GetBytes(account.Name)));
        }
    }
}