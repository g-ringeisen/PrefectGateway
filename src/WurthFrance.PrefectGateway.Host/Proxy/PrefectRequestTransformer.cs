using System.Net;
using System.Net.Http.Headers;
using System.Text;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Host.Http;
using Yarp.ReverseProxy.Forwarder;

namespace WurthFrance.PrefectGateway.Host.Proxy;

/// <summary>
/// Prépare la requête envoyée à Prefect :
/// - URL reconstruite à partir du chemin validé par le catalogue (jamais le chemin brut) ;
/// - liste blanche des headers transmis (les identifiants de l'utilisateur ne partent jamais) ;
/// - ajout de l'auth string admin du workspace.
/// </summary>
public sealed class PrefectRequestTransformer(PrefectWorkspace workspace, string encodedPath, ILogger logger) : HttpTransformer
{
    private static readonly HashSet<string> AllowedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Accept", "Accept-Encoding", "Accept-Language", "User-Agent",
        "X-Prefect-Api-Version", "Prefect-Csrf-Token", "Prefect-Csrf-Client",
        "traceparent", "tracestate",
    };

    public override async ValueTask TransformRequestAsync(
        HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
    {
        await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);

        foreach (var name in proxyRequest.Headers.Select(h => h.Key).ToList())
        {
            if (!AllowedRequestHeaders.Contains(name))
                proxyRequest.Headers.Remove(name);
        }

        if (!string.IsNullOrEmpty(workspace.AuthString))
        {
            proxyRequest.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(workspace.AuthString)));
        }

        // Concaténation de chaînes (et non new Uri(base, relatif)) : un segment comme "http:x"
        // ne doit jamais pouvoir être interprété comme une URL absolue.
        proxyRequest.RequestUri = new Uri(workspace.ApiBaseUrl.AbsoluteUri + encodedPath + httpContext.Request.QueryString.Value);
        proxyRequest.Headers.Host = null;
    }

    public override async ValueTask<bool> TransformResponseAsync(
        HttpContext httpContext, HttpResponseMessage? proxyResponse, CancellationToken cancellationToken)
    {
        // Un 401 de Prefect signifie que l'auth string configurée est fausse : c'est une erreur
        // de la gateway, pas de l'utilisateur. Ne pas lui renvoyer un 401 trompeur.
        if (proxyResponse?.StatusCode == HttpStatusCode.Unauthorized)
        {
            logger.LogError("Prefect a refusé l'auth string du workspace {WorkspaceId} (401). Vérifier la configuration.", workspace.Id);
            await PrefectErrors.WriteAsync(httpContext, StatusCodes.Status502BadGateway,
                "PrefectGateway could not authenticate to the Prefect server.");
            return false;
        }

        var copyBody = await base.TransformResponseAsync(httpContext, proxyResponse, cancellationToken);
        httpContext.Response.Headers.Remove("Set-Cookie");
        return copyBody;
    }
}
