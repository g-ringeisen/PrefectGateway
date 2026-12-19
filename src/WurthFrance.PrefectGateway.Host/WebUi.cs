using Microsoft.Extensions.FileProviders;

namespace WurthFrance.PrefectGateway.Host;

/// <summary>En-têtes de sécurité communs et fichiers de marque de l'interface web.</summary>
public static class WebUi
{
    /// <summary>
    /// Politique de contenu : tout vient de la gateway elle-même (y compris la connexion temps réel de
    /// Blazor). Les styles en ligne sont tolérés (fenêtre de reconnexion de Blazor) ; aucun script en
    /// ligne ni externe.
    /// </summary>
    private const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "same-origin";
            headers.XFrameOptions = "DENY";
            return next(context);
        });

    /// <summary>
    /// Dossier des fichiers de marque, servi sous /brand s'il existe. Ces fichiers (polices, logo) sont
    /// sous licence réservée au groupe Würth : ils ne sont pas versionnés et sont déposés au déploiement
    /// (Gateway:Ui:BrandPath, par défaut "brand" à côté de l'application).
    /// </summary>
    public static WebApplication UseBrandFiles(this WebApplication app)
    {
        var brandPath = Path.GetFullPath(
            app.Configuration["Gateway:Ui:BrandPath"] ?? "brand", app.Environment.ContentRootPath);
        if (Directory.Exists(brandPath))
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(brandPath),
                RequestPath = "/brand",
                OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public, max-age=86400",
            });
        }
        return app;
    }
}
