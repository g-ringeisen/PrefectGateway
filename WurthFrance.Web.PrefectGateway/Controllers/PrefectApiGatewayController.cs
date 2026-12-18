using Microsoft.AspNetCore.Mvc;
using System.Text;
using WurthFrance.Web.PrefectGateway.Models;
using WurthFrance.Web.PrefectGateway.Services;

namespace WurthFrance.WebServices.Controllers;

[ApiController]
[Route("/api/workspaces/{workspaceId}/{**path}")]
public class PrefectApiGatewayController : ControllerBase
{
    private const string HttpClientName = "PrefectApiGateway";

    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization", "Authorization",
        "TE", "Trailers", "Transfer-Encoding", "Upgrade", "Host", "Content-Length", "Content-Type"
    };

    private readonly IPrefectWorkspaceService _workspaceService;
    private readonly IGatewayAccountService _accountService;
    private readonly IPrefectApiPermissionService _rbacService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<PrefectApiGatewayController> _logger;

    private bool _useRbac = false;

    public PrefectApiGatewayController(
        IPrefectWorkspaceService workspaceService,
        IGatewayAccountService accountService,
        IPrefectApiPermissionService rbacService,
        IHttpClientFactory httpClientFactory,
        ILogger<PrefectApiGatewayController> logger)
    {
        _workspaceService = workspaceService;
        _accountService = accountService;
        _rbacService = rbacService;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS")]
    public async Task ProxyAsync(Guid workspaceId, string? path)
    {
        // 1. Récupérer les informations du workspace
        IPrefectWorkspace? workspace = await _workspaceService.GetWorkspaceAsync(workspaceId, HttpContext.RequestAborted);
        if (workspace is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            _logger.LogWarning("Workspace introuvable (workspaceId={WorkspaceId}, path={Path})", workspaceId, path);
            return;
        }

        // 2. Récupérer les informations du compte
        IGatewayAccount? account = await _accountService.ResolveAccountAsync(HttpContext, HttpContext.RequestAborted);

        // 3. Vérifier les permissions (si RBAC activé)
        if (_useRbac)
        {
            if (account is null)
            {
                Response.StatusCode = StatusCodes.Status401Unauthorized;
                _logger.LogWarning("Utilisateur non authentifié (workspaceId={WorkspaceId}, path={Path})", workspaceId, path);
                return;
            }

            // 3. Permissions effectives sur ce workspace
            var effectivePermissions = await _rbacService.GetEffectivePermissionsAsync(
                account.Id, workspace.Id, HttpContext.RequestAborted);

            if (effectivePermissions is null)
            {
                // utilisateur non membre du workspace
                Response.StatusCode = StatusCodes.Status403Forbidden;
                _logger.LogWarning("Utilisateur non autorisé (workspaceId={WorkspaceId}, accountId={AccountId}, path={Path})", workspaceId, account.Id, path);
                return;
            }

            // 4. Permission requise pour l'appel demandé
            PrefectApiPermission? requiredPermission = PrefectApiPermissions.Resolve(Request.Method, path ?? string.Empty);
            if (requiredPermission is null)
            {
                // Ressource/endpoint non cartographié -> on bloque par défaut (fail-closed)
                Response.StatusCode = StatusCodes.Status403Forbidden;
                _logger.LogWarning("Ressource non cartographiée pour le RBAC (workspaceId={WorkspaceId}, accountId={AccountId}, method={Method}, path={Path})", workspaceId, account.Id, Request.Method, path);
                return;
            }

            if ((effectivePermissions.Value & requiredPermission.Value) != requiredPermission.Value)
            {
                Response.StatusCode = StatusCodes.Status403Forbidden;
                _logger.LogWarning("Permission insuffisante pour l'appel (workspaceId={WorkspaceId}, accountId={AccountId}, method={Method}, path={Path}, requiredPermission={RequiredPermission}, effectivePermissions={EffectivePermissions})",
                    workspaceId, account.Id, Request.Method, path, requiredPermission.Value, effectivePermissions.Value);
                return;
            }
        }

        Uri targetUri = BuildTargetUri(workspace.ApiBaseUrl, path, Request.QueryString.Value);

        using HttpRequestMessage proxyRequest = new(new HttpMethod(Request.Method), targetUri);

        if (HttpMethods.IsPost(Request.Method) || HttpMethods.IsPut(Request.Method) || HttpMethods.IsPatch(Request.Method))
        {
            proxyRequest.Content = new StreamContent(Request.Body);
            if (Request.ContentType is not null)
            {
                proxyRequest.Content.Headers.TryAddWithoutValidation("Content-Type", Request.ContentType);
            }
        }
        
        foreach (var header in Request.Headers)
        {
            if (HopByHopHeaders.Contains(header.Key)) continue;

            if (!proxyRequest.Headers.TryAddWithoutValidation(header.Key, (IEnumerable<string>)header.Value!))
            {
                proxyRequest.Content?.Headers.TryAddWithoutValidation(header.Key, (IEnumerable<string>)header.Value!);
            }
        }

        ApplySecurityHeaders(proxyRequest, workspace, account);
        
        var client = _httpClientFactory.CreateClient(HttpClientName);

        HttpResponseMessage proxyResponse;
        try
        {
            proxyResponse = await client.SendAsync(
                proxyRequest,
                HttpCompletionOption.ResponseHeadersRead,
                HttpContext.RequestAborted);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Erreur en contactant Prefect pour le workspace {WorkspaceId} ({TargetUri})", workspaceId, targetUri);
            Response.StatusCode = StatusCodes.Status502BadGateway;
            await Response.WriteAsync("Erreur de communication avec le serveur Prefect.");
            return;
        }

        using (proxyResponse)
        {
            Response.StatusCode = (int)proxyResponse.StatusCode;

            foreach (var header in proxyResponse.Headers)
            {
                if (HopByHopHeaders.Contains(header.Key)) continue;
                Response.Headers[header.Key] = header.Value.ToArray();
            }

            foreach (var header in proxyResponse.Content.Headers)
            {
                if (HopByHopHeaders.Contains(header.Key)) continue;
                Response.Headers[header.Key] = header.Value.ToArray();
            }

            Response.Headers.Remove("transfer-encoding");

            await using var responseStream = await proxyResponse.Content.ReadAsStreamAsync(HttpContext.RequestAborted);
            await responseStream.CopyToAsync(Response.Body, HttpContext.RequestAborted);
        }
    }

    private static void ApplySecurityHeaders(HttpRequestMessage request, IPrefectWorkspace workspace, IGatewayAccount? account)
    {
        if (!string.IsNullOrWhiteSpace(workspace.ApiKey))
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", workspace.ApiKey);
        }
        else if (!string.IsNullOrWhiteSpace(workspace.AuthString))
        {
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(workspace.AuthString));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", encoded);
        }

        if(account is not null)
        {
            request.Headers.Add("X-Account-Id", account.Id.ToString());
            request.Headers.Add("X-Account-Name", Convert.ToBase64String(Encoding.UTF8.GetBytes(account.Name)));
        }
    }

    private static Uri BuildTargetUri(string apiBaseUrl, string? path, string? queryString)
    {
        var baseUri = apiBaseUrl.TrimEnd('/');
        var suffix = string.IsNullOrEmpty(path) ? string.Empty : "/" + path.TrimStart('/');
        return new Uri($"{baseUri}{suffix}{queryString}");
    }
}
