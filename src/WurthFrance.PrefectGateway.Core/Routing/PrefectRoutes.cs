namespace WurthFrance.PrefectGateway.Core.Routing;

/// <summary>
/// Catalogue des routes Prefect exposées par la gateway.
/// Ajouter une route ici l'ouvre à tous les utilisateurs ayant accès au workspace :
/// chaque ajout doit préciser son traitement et être couvert par un test.
/// </summary>
public static class PrefectRoutes
{
    public static RouteCatalog CreateDefault() => new(
    [
        // --- Technique : nécessaires au client Python `prefect` (aucune donnée métier) ---
        new("health", "GET", "health", RouteHandling.Passthrough),
        new("hello", "GET", "hello", RouteHandling.Passthrough),
        new("admin.version", "GET", "admin/version", RouteHandling.Passthrough),
        new("csrf-token", "GET", "csrf-token", RouteHandling.Passthrough),
    ]);
}
