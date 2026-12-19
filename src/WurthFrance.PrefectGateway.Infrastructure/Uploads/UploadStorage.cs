using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;

namespace WurthFrance.PrefectGateway.Infrastructure.Uploads;

/// <summary>Ce que le flux reçoit pour un fichier envoyé : un chemin (paramètre Path) ou une URL (paramètre AnyUrl).</summary>
public enum UploadTarget { Path, Url }

/// <summary>Envoi de fichiers possible dans un workspace, et sous quelle forme.</summary>
public sealed record UploadSettings(long MaxBytes, bool SupportsPath, bool SupportsUrl)
{
    public bool Supports(UploadTarget target) => target == UploadTarget.Path ? SupportsPath : SupportsUrl;
}

/// <summary>Un fichier déposé, pas encore transmis à un run.</summary>
/// <param name="RelativePath">Chemin sous la racine, séparé par "/" : "2026-12-19/{guid}/data.csv".</param>
public sealed record UploadedFile(
    Guid Id,
    string UserId,
    string WorkspaceId,
    Guid DeploymentId,
    string Parameter,
    string FileName,
    long Size,
    string RelativePath,
    DateTimeOffset CreatedAt);

/// <summary>Le fichier dépasse la taille permise : rien n'est conservé.</summary>
public sealed class UploadTooLargeException(long maxBytes)
    : Exception($"Le fichier dépasse la taille maximale ({maxBytes / (1024 * 1024)} Mo).")
{
    public long MaxBytes { get; } = maxBytes;
}

/// <summary>
/// Dépôt des fichiers envoyés depuis la fenêtre de lancement (voir <see cref="UploadOptions"/>).
///
/// Cycle de vie : <see cref="SaveAsync"/> écrit le fichier dès qu'il est choisi (point d'entrée HTTP) et le garde
/// « en attente » ; au lancement, <see cref="Resolve"/> donne la valeur à passer au flux et <see cref="Commit"/>
/// le confie au run. Un fichier abandonné (fenêtre fermée, autre fichier choisi) est supprimé par <see cref="Discard"/> ;
/// un fichier resté en attente plus de <see cref="PendingLifetime"/> (onglet fermé) et les dossiers plus vieux que
/// la durée de conservation sont supprimés par <see cref="Cleanup"/>.
///
/// Les fichiers en attente sont suivis en mémoire : après un redémarrage, un fichier envoyé mais pas encore lancé
/// doit être renvoyé (le dossier sera supprimé à la fin de la conservation).
/// </summary>
public sealed class UploadStorage(IOptionsMonitor<GatewayOptions> options, TimeProvider time, ILogger<UploadStorage> logger)
{
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromHours(24);

    private const int MaxFileNameLength = 120;
    private const string DateFormat = "yyyy-MM-dd";

    private readonly ConcurrentDictionary<Guid, UploadedFile> _pending = new();

    public UploadSettings? GetSettings(string workspaceId)
    {
        if (!options.CurrentValue.Workspaces.TryGetValue(workspaceId, out var ws) || ws.Uploads is not { } uploads)
            return null;
        return new UploadSettings(
            (long)uploads.MaxSizeMb * 1024 * 1024,
            !string.IsNullOrWhiteSpace(uploads.FlowRoot),
            !string.IsNullOrWhiteSpace(uploads.BaseUrl));
    }

    /// <summary>
    /// Écrit <paramref name="content"/> sous "{StorageRoot}/{date}/{guid}/{nom}". Au-delà de <paramref name="maxBytes"/>,
    /// le fichier partiel est supprimé et <see cref="UploadTooLargeException"/> levée.
    /// </summary>
    public async Task<UploadedFile> SaveAsync(
        string userId, string workspaceId, Guid deploymentId, string parameter, string fileName,
        Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        var uploads = Uploads(workspaceId);
        var id = Guid.NewGuid();
        var name = SanitizeFileName(fileName);
        var relative = $"{time.GetUtcNow().ToString(DateFormat, CultureInfo.InvariantCulture)}/{id:N}/{name}";
        var directory = Path.Combine(uploads.StorageRoot, Path.GetDirectoryName(relative.Replace('/', Path.DirectorySeparatorChar))!);
        Directory.CreateDirectory(directory);

        long size = 0;
        try
        {
            await using (var file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             bufferSize: 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    size += read;
                    if (size > maxBytes)
                        throw new UploadTooLargeException(maxBytes);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }
        }
        catch
        {
            TryDeleteDirectory(directory);
            throw;
        }

        var uploaded = new UploadedFile(id, userId, workspaceId, deploymentId, parameter, name, size, relative, time.GetUtcNow());
        _pending[id] = uploaded;
        return uploaded;
    }

    /// <summary>
    /// Valeur à transmettre au flux pour un fichier en attente : chemin vu du worker ou URL.
    /// Null si le fichier est inconnu (expiré, gateway redémarrée) ou n'a pas été envoyé par cet utilisateur pour ce paramètre.
    /// </summary>
    public string? Resolve(Guid id, string userId, string workspaceId, Guid deploymentId, string parameter, UploadTarget target)
    {
        if (!_pending.TryGetValue(id, out var file) || file.UserId != userId || file.WorkspaceId != workspaceId
            || file.DeploymentId != deploymentId || file.Parameter != parameter)
            return null;

        var uploads = Uploads(workspaceId);
        return target switch
        {
            UploadTarget.Path when !string.IsNullOrWhiteSpace(uploads.FlowRoot) => ToFlowPath(uploads.FlowRoot, file.RelativePath),
            UploadTarget.Url when !string.IsNullOrWhiteSpace(uploads.BaseUrl) => ToUrl(uploads.BaseUrl, file.RelativePath),
            _ => null,
        };
    }

    /// <summary>Le fichier a été transmis à un run : il n'est plus en attente, la durée de conservation s'applique.</summary>
    public void Commit(Guid id) => _pending.TryRemove(id, out _);

    /// <summary>Supprime un fichier en attente envoyé par cet utilisateur (fenêtre fermée, fichier remplacé).</summary>
    public void Discard(Guid id, string userId)
    {
        if (_pending.TryGetValue(id, out var file) && file.UserId == userId && _pending.TryRemove(id, out _))
            DeleteFile(file);
    }

    /// <summary>
    /// Supprime les fichiers restés en attente plus de <see cref="PendingLifetime"/> et, dans chaque racine, les
    /// dossiers datés plus vieux que la durée de conservation. Seuls les dossiers nommés "aaaa-mm-jj" sont touchés.
    /// </summary>
    public void Cleanup()
    {
        var now = time.GetUtcNow();
        foreach (var file in _pending.Values.Where(f => now - f.CreatedAt > PendingLifetime))
        {
            if (_pending.TryRemove(file.Id, out _))
                DeleteFile(file);
        }

        var roots = options.CurrentValue.Workspaces.Values
            .Select(ws => ws.Uploads)
            .OfType<UploadOptions>()
            .GroupBy(u => Path.GetFullPath(u.StorageRoot), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Root: g.Key, RetentionDays: g.Max(u => u.RetentionDays)));

        foreach (var (root, retentionDays) in roots)
        {
            var oldest = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-retentionDays);
            try
            {
                if (!Directory.Exists(root))
                    continue;
                foreach (var directory in Directory.EnumerateDirectories(root))
                {
                    if (DateOnly.TryParseExact(Path.GetFileName(directory), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                        && day < oldest)
                    {
                        Directory.Delete(directory, recursive: true);
                        logger.LogInformation("Fichiers envoyés supprimés (conservation {RetentionDays} jours) : {Directory}", retentionDays, directory);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Nettoyage des fichiers envoyés impossible dans {Root}", root);
            }
        }
    }

    // ---------- Noms et chemins ----------

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Nom de fichier sûr sous Windows comme sous Linux : sans dossier, sans caractère interdit ni de contrôle,
    /// sans point ni espace final, raccourci en gardant l'extension ; "fichier" s'il ne reste rien.
    /// </summary>
    public static string SanitizeFileName(string fileName)
    {
        var name = fileName.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];

        var builder = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormC))
            builder.Append(char.IsControl(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' ? '_' : c);
        name = builder.ToString().Trim().TrimEnd('.', ' ');

        if (name.Length > MaxFileNameLength)
        {
            var extension = Path.GetExtension(name);
            if (extension.Length > 20)
                extension = "";
            name = name[..(MaxFileNameLength - extension.Length)].TrimEnd('.', ' ') + extension;
        }

        if (name.Length == 0 || name.Trim('.').Length == 0)
            return "fichier";
        if (ReservedNames.Contains(Path.GetFileNameWithoutExtension(name)))
            name = "_" + name;
        return name;
    }

    /// <summary>Chemin vu du worker : la racine suivie du chemin relatif, avec le séparateur de la racine ("\" ou "/").</summary>
    public static string ToFlowPath(string flowRoot, string relativePath)
    {
        var separator = flowRoot.Contains('\\') && !flowRoot.Contains('/') ? '\\' : '/';
        return flowRoot.TrimEnd('/', '\\') + separator + relativePath.Replace('/', separator);
    }

    /// <summary>URL du fichier : l'URL de base suivie du chemin relatif, chaque segment encodé.</summary>
    public static string ToUrl(string baseUrl, string relativePath) =>
        baseUrl.TrimEnd('/') + "/" + string.Join('/', relativePath.Split('/').Select(Uri.EscapeDataString));

    private UploadOptions Uploads(string workspaceId) =>
        options.CurrentValue.Workspaces.TryGetValue(workspaceId, out var ws) && ws.Uploads is { } uploads
            ? uploads
            : throw new InvalidOperationException($"Envoi de fichiers non configuré pour le workspace '{workspaceId}'.");

    private void DeleteFile(UploadedFile file)
    {
        if (!options.CurrentValue.Workspaces.TryGetValue(file.WorkspaceId, out var ws) || ws.Uploads is not { } uploads)
            return;
        var path = Path.Combine(uploads.StorageRoot, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        TryDeleteDirectory(Path.GetDirectoryName(path)!);
    }

    private void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Suppression impossible du dossier {Directory}", directory);
        }
    }
}
