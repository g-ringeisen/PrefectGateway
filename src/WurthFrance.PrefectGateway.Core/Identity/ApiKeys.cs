using System.Security.Cryptography;
using System.Text;

namespace WurthFrance.PrefectGateway.Core.Identity;

/// <summary>
/// Clé API personnelle stockée côté gateway. Seule l'empreinte (SHA-256) est conservée.
/// </summary>
public sealed record ApiKeyRecord(
    string KeyId,
    string UserId,
    string DisplayName,
    IReadOnlySet<string> Groups,
    string Hash,
    DateTimeOffset? ExpiresAt)
{
    public bool IsExpired(DateTimeOffset now) => ExpiresAt is { } expiry && expiry <= now;
}

public interface IApiKeyStore
{
    ValueTask<ApiKeyRecord?> FindByHashAsync(string hash, CancellationToken cancellationToken = default);
}

/// <summary>
/// Format des clés : <c>pgw_</c> + 43 caractères base64url (32 octets aléatoires).
/// Le préfixe permet de distinguer une clé gateway d'un autre jeton Bearer.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "pgw_";
    private const int SecretBytes = 32;

    public static string Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(SecretBytes);
        return Prefix + Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool LooksLikeApiKey(string? value) =>
        value is not null
        && value.StartsWith(Prefix, StringComparison.Ordinal)
        && value.Length > Prefix.Length + 20
        && value.Length < 200;

    /// <summary>
    /// Empreinte SHA-256 en hexadécimal minuscule. Un hachage rapide suffit :
    /// les clés sont aléatoires (256 bits), pas des mots de passe choisis par un humain.
    /// </summary>
    public static string Hash(string apiKey) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
}
