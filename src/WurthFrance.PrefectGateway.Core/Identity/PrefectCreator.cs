using System.Security.Cryptography;
using System.Text;

namespace WurthFrance.PrefectGateway.Core.Identity;

/// <summary>
/// Auteur d'un run tel que Prefect l'enregistre (<c>created_by</c>, « Created By » dans son interface).
///
/// Prefect ne renseigne ce champ qu'à partir des headers <c>Prefect-Automation-ID</c> et <c>Prefect-Automation-Name</c>,
/// prévus pour ses automatisations et non documentés. La gateway les pose au lancement avec l'identifiant de
/// l'utilisateur ; <c>created_by.type</c> vaut donc toujours "AUTOMATION". Un utilisateur se distingue d'une vraie
/// automatisation par son id, calculé à partir du nom enregistré (voir <see cref="IsUser"/>).
/// </summary>
public static class PrefectCreator
{
    public const string IdHeader = "Prefect-Automation-ID";
    public const string NameHeader = "Prefect-Automation-Name";

    /// <summary>Ne jamais changer : les runs déjà lancés ne seraient plus reconnus ni retrouvés par « Mes exécutions ».</summary>
    private static readonly Guid UserNamespace = new("c1b0f0a4-5d0e-4b57-9a3f-7e2d86c4b913");

    /// <summary>Id Prefect de l'utilisateur : UUID version 5 (RFC 9562), toujours le même, sans tenir compte de la casse.</summary>
    public static Guid IdFor(string userId)
    {
        var name = Encoding.UTF8.GetBytes(userId.Normalize(NormalizationForm.FormC).ToLowerInvariant());
        var hash = SHA1.HashData([.. UserNamespace.ToByteArray(bigEndian: true), .. name]);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50); // version 5
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80); // variante RFC
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>Headers à envoyer à Prefect pour que <c>created_by</c> désigne l'utilisateur (nom en base64, attendu par Prefect).</summary>
    public static IReadOnlyDictionary<string, string> HeadersFor(string userId) => new Dictionary<string, string>
    {
        [IdHeader] = IdFor(userId).ToString(),
        [NameHeader] = Convert.ToBase64String(Encoding.UTF8.GetBytes(userId)),
    };

    /// <summary>Vrai si ce créateur est un utilisateur de la gateway, et non une automatisation Prefect.</summary>
    public static bool IsUser(Guid? id, string? displayValue) =>
        id is not null && !string.IsNullOrEmpty(displayValue) && id == IdFor(displayValue);
}
