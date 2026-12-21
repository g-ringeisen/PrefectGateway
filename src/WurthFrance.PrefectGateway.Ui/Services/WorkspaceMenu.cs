namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Entrée du menu latéral propre à un workspace.</summary>
/// <param name="Path">Segment de l'URL : /ui/{workspace}/{path}.</param>
public sealed record WorkspaceMenuItem(string Label, string Icon, string Path);

/// <summary>Menus d'un workspace et leurs URL. Le premier est la page d'arrivée.</summary>
public static class WorkspaceMenu
{
    public static readonly IReadOnlyList<WorkspaceMenuItem> Items =
    [
        new("Tableau de bord", "layout-dashboard", "dashboard"),
        new("Flux", "workflow", "flows"),
        new("Exécutions", "list", "runs"),
    ];

    public static string Url(string workspaceId, WorkspaceMenuItem item) => $"ui/{Uri.EscapeDataString(workspaceId)}/{item.Path}";

    /// <summary>Page d'arrivée d'un workspace : le tableau de bord.</summary>
    public static string HomeUrl(string workspaceId) => Url(workspaceId, Items[0]);

    /// <summary>
    /// Page où mène un changement de workspace : le même menu. Le détail d'un flux ou d'une exécution, propre à son
    /// workspace, ramène à la liste ; une page hors workspace (« Clés API ») mène au tableau de bord. Les filtres ne
    /// suivent pas : flux et tags diffèrent d'un workspace à l'autre.
    /// </summary>
    /// <param name="relativePath">Page courante, relative à la racine du site.</param>
    public static string SwitchUrl(string workspaceId, string relativePath)
    {
        var current = relativePath.Split('?', '#')[0].Split('/') is ["ui", _, var path, ..]
            ? Items.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            : null;
        return Url(workspaceId, current ?? Items[0]);
    }
}
