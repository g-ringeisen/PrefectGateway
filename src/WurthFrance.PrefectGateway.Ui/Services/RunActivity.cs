namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Colonne « Activité » de la liste des flux, sur le modèle de l'interface Prefect : une barre par run récent,
/// du plus ancien (à gauche) au plus récent (à droite), colorée selon l'état, de hauteur proportionnelle à la
/// durée (relative au run le plus long de la série). Les emplacements sans run sont des points gris, à gauche.
/// </summary>
public static class RunActivity
{
    /// <summary>Nombre de runs affichés par déploiement.</summary>
    public const int BarCount = 10;

    /// <param name="Run">Run de l'emplacement, null pour un emplacement vide.</param>
    /// <param name="Height">Hauteur relative, de 0 (point) à 1 (run le plus long de la série).</param>
    public sealed record Bar(FlowRun? Run, double Height);

    /// <summary>Barres à afficher, à partir des runs du plus récent au plus ancien.</summary>
    public static IReadOnlyList<Bar> Build(IEnumerable<FlowRun> newestFirst, int barCount = BarCount)
    {
        var runs = newestFirst.Take(barCount).Reverse().ToList();
        var longest = runs.Select(Duration).DefaultIfEmpty(0).Max();
        return Enumerable.Repeat(new Bar(null, 0), barCount - runs.Count)
            .Concat(runs.Select(run => new Bar(run, longest > 0 ? Duration(run) / longest : 0)))
            .ToList();
    }

    /// <summary>Durée du run en secondes ; pour un run en cours, durée écoulée estimée par Prefect.</summary>
    public static double Duration(FlowRun run) =>
        Math.Max(0, run.StateType == "RUNNING" ? run.EstimatedRunTime ?? run.TotalRunTime ?? 0 : run.TotalRunTime ?? 0);
}
