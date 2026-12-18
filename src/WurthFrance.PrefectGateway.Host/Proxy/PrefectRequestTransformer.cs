using System.Net;
using System.Net.Http.Headers;
using System.Text;
using WurthFrance.PrefectGateway.Core.Workspaces;
using WurthFrance.PrefectGateway.Host.Http;
using Yarp.ReverseProxy.Forwarder;

namespace WurthFrance.PrefectGateway.Host.Proxy;

/// <summary>Résultat de l'inspection d'une réponse Prefect avant de la renvoyer.</summary>
public enum ResponseVerdict
{
    Allow,
    /// <summary>Objet hors de portée : remplacé par un 404.</summary>
    Deny,
    /// <summary>Vérification impossible (Prefect injoignable…) : refus par défaut, 502.</summary>
    Unavailable,
}

/// <summary>Inspecte le corps (JSON) d'une réponse Prefect réussie.</summary>
public delegate ValueTask<ResponseVerdict> ResponseInspector(byte[] body, CancellationToken cancellationToken);

/// <summary>
/// Prépare la requête envoyée à Prefect :
/// - URL reconstruite à partir du chemin validé par le catalogue (jamais le chemin brut) ;
/// - liste blanche des headers transmis (les identifiants de l'utilisateur ne partent jamais) ;
/// - ajout de l'auth string admin du workspace.
/// Et, si demandé, inspecte la réponse avant de la renvoyer (vérification de portée).
/// </summary>
public sealed class PrefectRequestTransformer(
    PrefectWorkspace workspace,
    string encodedPath,
    ILogger logger,
    bool forwardQueryString = true,
    ResponseInspector? inspector = null,
    string notFoundDetail = "Not found.") : HttpTransformer
{
    /// <summary>Taille maximale d'une réponse inspectée (lue en mémoire).</summary>
    public const int MaxInspectedResponseBytes = 5 * 1024 * 1024;

    private static readonly HashSet<string> AllowedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Accept", "Accept-Encoding", "Accept-Language", "User-Agent",
        "X-Prefect-Api-Version", "Prefect-Csrf-Token", "Prefect-Csrf-Client",
        "traceparent", "tracestate",
    };

    /// <summary>Vrai si l'inspection a refusé la réponse ou échoué (pour l'audit).</summary>
    public ResponseVerdict? Verdict { get; private set; }

    public override async ValueTask TransformRequestAsync(
        HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
    {
        await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);

        foreach (var name in proxyRequest.Headers.Select(h => h.Key).ToList())
        {
            if (!AllowedRequestHeaders.Contains(name))
                proxyRequest.Headers.Remove(name);
        }

        // Une réponse inspectée doit arriver en clair (Prefect compresse en gzip au-delà de 1 Ko).
        if (inspector is not null)
            proxyRequest.Headers.Remove("Accept-Encoding");

        if (!string.IsNullOrEmpty(workspace.AuthString))
        {
            proxyRequest.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(workspace.AuthString)));
        }

        // Concaténation de chaînes (et non new Uri(base, relatif)) : un segment comme "http:x"
        // ne doit jamais pouvoir être interprété comme une URL absolue.
        var query = forwardQueryString ? httpContext.Request.QueryString.Value : null;
        proxyRequest.RequestUri = new Uri(workspace.ApiBaseUrl.AbsoluteUri + encodedPath + query);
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

        if (inspector is null || proxyResponse is null || !proxyResponse.IsSuccessStatusCode)
        {
            var copyBody = await base.TransformResponseAsync(httpContext, proxyResponse, cancellationToken);
            httpContext.Response.Headers.Remove("Set-Cookie");
            return copyBody;
        }

        if (proxyResponse.Content.Headers.ContentLength > MaxInspectedResponseBytes)
        {
            await PrefectErrors.WriteAsync(httpContext, StatusCodes.Status502BadGateway, "Prefect response too large to be checked.");
            Verdict = ResponseVerdict.Deny;
            return false;
        }

        var body = await proxyResponse.Content.ReadAsByteArrayAsync(cancellationToken);
        if (body.Length > MaxInspectedResponseBytes)
        {
            await PrefectErrors.WriteAsync(httpContext, StatusCodes.Status502BadGateway, "Prefect response too large to be checked.");
            Verdict = ResponseVerdict.Deny;
            return false;
        }

        Verdict = await inspector(body, cancellationToken);
        if (Verdict == ResponseVerdict.Unavailable)
        {
            await PrefectErrors.WriteAsync(httpContext, StatusCodes.Status502BadGateway, "PrefectGateway could not verify access to this object.");
            return false;
        }
        if (Verdict == ResponseVerdict.Deny)
        {
            await PrefectErrors.WriteAsync(httpContext, StatusCodes.Status404NotFound, notFoundDetail);
            return false;
        }

        await base.TransformResponseAsync(httpContext, proxyResponse, cancellationToken);
        httpContext.Response.Headers.Remove("Set-Cookie");
        httpContext.Response.Headers.Remove("Content-Encoding");
        httpContext.Response.ContentLength = body.Length;
        await httpContext.Response.Body.WriteAsync(body, cancellationToken);
        return false;
    }
}
