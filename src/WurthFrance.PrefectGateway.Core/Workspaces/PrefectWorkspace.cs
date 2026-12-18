namespace WurthFrance.PrefectGateway.Core.Workspaces;

/// <summary>
/// Un serveur Prefect exposé par la gateway.
/// Les utilisateurs l'atteignent via <c>/api/workspaces/{Id}/...</c>.
/// </summary>
/// <param name="Id">Identifiant court utilisé dans l'URL (ex. "production").</param>
/// <param name="Name">Nom affiché.</param>
/// <param name="ApiBaseUrl">URL de base de l'API Prefect, ex. "http://prefect:4200/api".</param>
/// <param name="AuthString">Valeur de PREFECT_SERVER_API_AUTH_STRING ("user:password"). Secret : ne jamais journaliser.</param>
public sealed record PrefectWorkspace(string Id, string Name, Uri ApiBaseUrl, string? AuthString)
{
    public override string ToString() => $"PrefectWorkspace {{ Id = {Id}, Name = {Name}, ApiBaseUrl = {ApiBaseUrl} }}";
}

public interface IWorkspaceStore
{
    ValueTask<PrefectWorkspace?> FindAsync(string workspaceId, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<PrefectWorkspace>> ListAsync(CancellationToken cancellationToken = default);
}
