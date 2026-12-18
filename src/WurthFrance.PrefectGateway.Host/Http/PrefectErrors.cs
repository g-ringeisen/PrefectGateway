namespace WurthFrance.PrefectGateway.Host.Http;

/// <summary>
/// Erreurs au format de l'API Prefect (<c>{"detail": "..."}</c>), pour que le client Python
/// les remonte proprement.
/// </summary>
public static class PrefectErrors
{
    public static Task WriteAsync(HttpContext context, int statusCode, string detail)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(new { detail }, context.RequestAborted);
    }
}
