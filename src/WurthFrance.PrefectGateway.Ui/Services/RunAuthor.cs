using WurthFrance.PrefectGateway.Core.Filtering;
using WurthFrance.PrefectGateway.Core.Identity;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Qui a lancé un run : l'utilisateur de la gateway (<see cref="PrefectCreator"/>, posé au lancement depuis
/// l'interface ou le client Python ; tag <c>gw-user:</c> pour les anciens runs), sinon l'origine connue de Prefect (planification, automatisation).
/// Un run créé directement sur Prefect, sans passer par la gateway, n'a pas d'auteur connu.
/// </summary>
public static class RunAuthor
{
    public enum Kind { User, Schedule, Automation }

    /// <param name="Label">Texte affiché : identifiant de l'utilisateur, « Planification »…</param>
    /// <param name="Detail">Infobulle : précision sur l'origine.</param>
    public sealed record Author(Kind Kind, string Label, string Detail);

    /// <summary>Auteur du run, null s'il est inconnu.</summary>
    public static Author? Describe(FlowRun run)
    {
        var creator = run.CreatedBy;
        if (PrefectCreator.IsUser(creator?.Id, creator?.DisplayValue))
            return GatewayUser(creator!.DisplayValue!);

        var userTag = run.Tags?.FirstOrDefault(t =>
            t.StartsWith(PrefectActionRewriter.UserTagPrefix, StringComparison.Ordinal)
            && t.Length > PrefectActionRewriter.UserTagPrefix.Length);
        if (userTag is not null)
            return GatewayUser(userTag[PrefectActionRewriter.UserTagPrefix.Length..]);

        switch (creator?.Type)
        {
            case "SCHEDULE":
                return new Author(Kind.Schedule, "Planification", "Créé par la planification du flux");
            case "AUTOMATION":
                return new Author(Kind.Automation, "Automatisation",
                    string.IsNullOrEmpty(creator.DisplayValue) ? "Créé par une automatisation Prefect" : $"Automatisation Prefect : {creator.DisplayValue}");
            case "USER" when !string.IsNullOrEmpty(creator.DisplayValue):
                return new Author(Kind.User, creator.DisplayValue, $"Lancé dans Prefect par {creator.DisplayValue}");
        }

        return run.AutoScheduled == true
            ? new Author(Kind.Schedule, "Planification", "Créé par la planification du flux")
            : null;
    }

    private static Author GatewayUser(string userId) => new(Kind.User, userId, $"Lancé via PrefectGateway par {userId}");
}
