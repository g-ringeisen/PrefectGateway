namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Flux proposé au lancement rapide : un déploiement et le nom du flux Prefect qu'il exécute.</summary>
public sealed record FlowOption(Deployment Deployment, string FlowName);

/// <summary>Autocomplétion du lancement rapide (Components/FlowPicker.razor).</summary>
public static class FlowSearch
{
    /// <summary>
    /// Flux dont le nom, le flux Prefect ou les tags contiennent chacun des mots saisis, sans tenir compte des
    /// majuscules ni des accents. Ceux dont le nom commence par la saisie viennent d'abord, puis par ordre alphabétique.
    /// </summary>
    public static List<FlowOption> Find(IEnumerable<FlowOption> options, string text)
    {
        return options
            .Where(o => FilterText.Matches(text, Texts(o)))
            .OrderBy(o => FilterText.StartsWith(o.Deployment.Name, text) ? 0 : 1)
            .ThenBy(o => o.Deployment.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(o => o.FlowName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string[] Texts(FlowOption option) =>
        [option.Deployment.Name, option.FlowName, .. option.Deployment.Tags ?? []];
}
