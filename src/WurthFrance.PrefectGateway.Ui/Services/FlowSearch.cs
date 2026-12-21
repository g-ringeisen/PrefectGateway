using System.Globalization;

namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>Flux proposé au lancement rapide : un déploiement et le nom du flux Prefect qu'il exécute.</summary>
public sealed record FlowOption(Deployment Deployment, string FlowName);

/// <summary>Autocomplétion du lancement rapide (Components/FlowPicker.razor).</summary>
public static class FlowSearch
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    private static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;

    /// <summary>
    /// Flux dont le nom, le flux Prefect ou les tags contiennent chacun des mots saisis, sans tenir compte des
    /// majuscules ni des accents. Ceux dont le nom commence par la saisie viennent d'abord, puis par ordre alphabétique.
    /// </summary>
    public static List<FlowOption> Find(IEnumerable<FlowOption> options, string text)
    {
        var needle = text.Trim();
        var words = needle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return options
            .Where(o => words.All(word => Texts(o).Any(t => Compare.IndexOf(t, word, Loose) >= 0)))
            .OrderBy(o => Compare.IsPrefix(o.Deployment.Name, needle, Loose) ? 0 : 1)
            .ThenBy(o => o.Deployment.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(o => o.FlowName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static IEnumerable<string> Texts(FlowOption option) =>
        [option.Deployment.Name, option.FlowName, .. option.Deployment.Tags ?? []];
}
