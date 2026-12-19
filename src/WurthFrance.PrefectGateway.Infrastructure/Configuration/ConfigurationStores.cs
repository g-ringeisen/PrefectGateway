using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Core.Access;
using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Core.Workspaces;

namespace WurthFrance.PrefectGateway.Infrastructure.Configuration;

/// <summary>
/// Workspaces et clés API lus depuis la configuration.
/// Relit la configuration à chaque modification (IOptionsMonitor).
/// </summary>
public sealed partial class ConfigurationStores : IWorkspaceStore, IApiKeyStore
{
    private readonly IOptionsMonitor<GatewayOptions> _options;

    public ConfigurationStores(IOptionsMonitor<GatewayOptions> options) => _options = options;

    public ValueTask<PrefectWorkspace?> FindAsync(string workspaceId, CancellationToken cancellationToken = default)
    {
        if (!_options.CurrentValue.Workspaces.TryGetValue(workspaceId, out var ws))
            return ValueTask.FromResult<PrefectWorkspace?>(null);
        return ValueTask.FromResult<PrefectWorkspace?>(ToWorkspace(workspaceId, ws));
    }

    public ValueTask<IReadOnlyList<PrefectWorkspace>> ListAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PrefectWorkspace> list = _options.CurrentValue.Workspaces
            .Select(kv => ToWorkspace(kv.Key, kv.Value))
            .ToList();
        return ValueTask.FromResult(list);
    }

    public ValueTask<ApiKeyRecord?> FindByHashAsync(string hash, CancellationToken cancellationToken = default)
    {
        var key = _options.CurrentValue.ApiKeys.FirstOrDefault(k =>
            System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(k.Hash.ToLowerInvariant()),
                System.Text.Encoding.ASCII.GetBytes(hash)));

        if (key is null)
            return ValueTask.FromResult<ApiKeyRecord?>(null);

        return ValueTask.FromResult<ApiKeyRecord?>(new ApiKeyRecord(
            key.Id,
            key.UserId,
            key.DisplayName ?? key.UserId,
            key.Groups.ToHashSet(StringComparer.OrdinalIgnoreCase),
            key.Hash,
            key.ExpiresAt));
    }

    private static PrefectWorkspace ToWorkspace(string id, WorkspaceOptions ws) =>
        new(id, ws.Name ?? id, new Uri(ws.ApiUrl.TrimEnd('/') + "/"), ws.AuthString);

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,62}$")]
    internal static partial Regex WorkspaceIdPattern();
}

/// <summary>Valide la configuration au démarrage pour échouer tôt plutôt qu'à la première requête.</summary>
public sealed class GatewayOptionsValidator : IValidateOptions<GatewayOptions>
{
    public ValidateOptionsResult Validate(string? name, GatewayOptions options)
    {
        var errors = new List<string>();

        foreach (var (id, ws) in options.Workspaces)
        {
            if (!ConfigurationStores.WorkspaceIdPattern().IsMatch(id))
                errors.Add($"Workspace '{id}' : identifiant invalide (attendu : minuscules, chiffres, tirets).");
            if (!Uri.TryCreate(ws.ApiUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                errors.Add($"Workspace '{id}' : ApiUrl doit être une URL http(s) absolue.");
            if (ws.AuthString is { } auth && !auth.Contains(':'))
                errors.Add($"Workspace '{id}' : AuthString doit être au format 'user:password'.");
            if (ws.Uploads is { } uploads)
                ValidateUploads($"Workspace '{id}', Uploads", uploads, errors);

            for (var i = 0; i < ws.Grants.Count; i++)
            {
                var grant = ws.Grants[i];
                var where = $"Workspace '{id}', droit #{i}";
                if (grant.Principals.Count == 0)
                    errors.Add($"{where} : Principals vide.");
                foreach (var principal in grant.Principals)
                {
                    var parts = principal.Split(':', 2);
                    if (parts.Length != 2 || parts[1].Length == 0 || parts[0].ToLowerInvariant() is not ("user" or "group"))
                        errors.Add($"{where} : principal '{principal}' invalide (attendu 'user:...' ou 'group:...').");
                }
                foreach (var action in grant.Actions)
                {
                    if (!Enum.TryParse<DeploymentAction>(action, ignoreCase: true, out var parsed) || parsed == DeploymentAction.None
                        || !Enum.IsDefined(parsed))
                        errors.Add($"{where} : action '{action}' inconnue (View, Run, Cancel, ChangeState).");
                }
                var d = grant.Deployments;
                if (!d.All && d.Tags.Count == 0 && d.Names.Count == 0 && d.Ids.Count == 0)
                    errors.Add($"{where} : aucun déploiement sélectionné (All, Tags, Names ou Ids).");
                foreach (var fullName in d.Names)
                {
                    if (fullName.Split('/') is not [{ Length: > 0 }, { Length: > 0 }])
                        errors.Add($"{where} : nom '{fullName}' invalide (attendu 'flux/déploiement').");
                }
            }
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in options.ApiKeys)
        {
            if (string.IsNullOrWhiteSpace(key.Id) || !ids.Add(key.Id))
                errors.Add($"Clé API '{key.Id}' : Id manquant ou dupliqué.");
            if (string.IsNullOrWhiteSpace(key.UserId))
                errors.Add($"Clé API '{key.Id}' : UserId manquant.");
            if (key.Hash.Length != 64 || !key.Hash.All(Uri.IsHexDigit))
                errors.Add($"Clé API '{key.Id}' : Hash doit être un SHA-256 hexadécimal (64 caractères).");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void ValidateUploads(string where, UploadOptions uploads, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(uploads.StorageRoot) || !Path.IsPathFullyQualified(uploads.StorageRoot))
            errors.Add($"{where} : StorageRoot doit être un chemin absolu.");
        if (string.IsNullOrWhiteSpace(uploads.FlowRoot) && string.IsNullOrWhiteSpace(uploads.BaseUrl))
            errors.Add($"{where} : renseigner FlowRoot (paramètres Path), BaseUrl (paramètres URL) ou les deux.");
        if (!string.IsNullOrWhiteSpace(uploads.BaseUrl)
            && (!Uri.TryCreate(uploads.BaseUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https")))
            errors.Add($"{where} : BaseUrl doit être une URL http(s) absolue.");
        if (uploads.MaxSizeMb <= 0)
            errors.Add($"{where} : MaxSizeMb doit être positif.");
        if (uploads.RetentionDays <= 0)
            errors.Add($"{where} : RetentionDays doit être positif.");
    }
}
