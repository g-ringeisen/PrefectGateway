namespace WurthFrance.PrefectGateway.Core.Routing;

/// <summary>
/// Traitement appliqué à une route exposée. Chaque valeur décrit comment la portée
/// de l'utilisateur (déploiements visibles) est appliquée.
/// </summary>
public enum RouteHandling
{
    /// <summary>Transmise telle quelle (routes techniques sans donnée métier).</summary>
    Passthrough,

    /// <summary>Liste filtrée : le corps JSON est réécrit pour restreindre "deployments" (deployments, flows, flow_runs, task_runs, artifacts).</summary>
    ScopedList,

    /// <summary>logs/filter : flow_run_id.any_ obligatoire, restreint aux runs autorisés.</summary>
    ScopedLogs,

    /// <summary>Le paramètre {id} du chemin est un déploiement : vérifié avant transfert.</summary>
    PathDeployment,

    /// <summary>Le paramètre {id} du chemin est un flux : vérifié avant transfert.</summary>
    PathFlow,

    /// <summary>Le paramètre {id} du chemin est un flow run : son déploiement est vérifié avant transfert.</summary>
    PathFlowRun,

    /// <summary>La réponse est un déploiement : son "id" est vérifié avant de la renvoyer.</summary>
    ResponseDeployment,

    /// <summary>La réponse est un flux : son "id" est vérifié avant de la renvoyer.</summary>
    ResponseFlow,

    /// <summary>La réponse est un flow run : son "deployment_id" est vérifié avant de la renvoyer.</summary>
    ResponseFlowRun,

    /// <summary>La réponse porte un "flow_run_id" (task run, artefact) : le déploiement de ce run est vérifié.</summary>
    ResponseOwnedByFlowRun,

    /// <summary>Lancement d'un run : droit Run sur le déploiement {id}, corps en liste blanche, tag d'auteur ajouté.</summary>
    RunDeployment,

    /// <summary>Pause ou reprise de la planification : droit Run sur le déploiement {id}, sans corps.</summary>
    PauseDeployment,

    /// <summary>
    /// Changement d'état d'un run {id}, selon l'état demandé : annulation (CANCELLING, droit Cancel),
    /// retry d'un run terminé (SCHEDULED « AwaitingRetry », droit Run) ou état forcé d'un run terminé
    /// (COMPLETED, FAILED, CANCELLED, CRASHED, droit ChangeState). Tout autre état est refusé.
    /// </summary>
    SetFlowRunState,
}

/// <summary>
/// Une route de l'API Prefect exposée par la gateway.
/// Template : segments séparés par '/', littéraux ou paramètres <c>{nom}</c> / <c>{nom:uuid}</c>.
/// <paramref name="NotFoundDetail"/> : message renvoyé (404) quand l'objet est hors de portée,
/// identique à celui d'un objet inexistant pour ne pas révéler son existence.
/// </summary>
public sealed record RouteRule(
    string Name,
    string Method,
    string Template,
    RouteHandling Handling,
    string NotFoundDetail = "Not found.");

public enum RouteMatchStatus
{
    Matched,
    /// <summary>Chemin mal formé ou suspect (segments vides, '..', caractères encodés…).</summary>
    InvalidPath,
    /// <summary>Route absente du catalogue : refusée par défaut.</summary>
    NotExposed,
}

public sealed record RouteMatchResult(
    RouteMatchStatus Status,
    RouteRule? Rule = null,
    IReadOnlyList<string>? Segments = null,
    IReadOnlyDictionary<string, string>? Values = null)
{
    /// <summary>Chemin relatif à transmettre à Prefect, chaque segment encodé pour l'URL.</summary>
    public string? EncodedPath => Segments is null ? null : string.Join('/', Segments.Select(Uri.EscapeDataString));
}

/// <summary>
/// Liste blanche des routes Prefect. Toute route absente est refusée.
/// Le chemin transmis à Prefect est toujours le chemin normalisé qui a été validé ici,
/// jamais le chemin brut reçu.
/// </summary>
public sealed class RouteCatalog
{
    private readonly IReadOnlyList<CompiledRule> _rules;

    public RouteCatalog(IEnumerable<RouteRule> rules)
    {
        var compiled = new List<CompiledRule>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            if (!seen.Add($"{rule.Method} {rule.Template}"))
                throw new ArgumentException($"Route dupliquée dans le catalogue : {rule.Method} {rule.Template}");
            compiled.Add(CompiledRule.Compile(rule));
        }
        _rules = compiled;
    }

    public IReadOnlyList<RouteRule> Rules => _rules.Select(r => r.Rule).ToList();

    public RouteMatchResult Match(string method, string? path)
    {
        if (!TryNormalize(path, out var segments))
            return new RouteMatchResult(RouteMatchStatus.InvalidPath);

        CompiledRule? best = null;
        Dictionary<string, string>? bestValues = null;

        foreach (var rule in _rules)
        {
            if (!string.Equals(rule.Rule.Method, method, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!rule.TryMatch(segments, out var values))
                continue;
            // À correspondance égale, la règle la plus spécifique (plus de littéraux) gagne.
            if (best is null || rule.LiteralCount > best.LiteralCount)
            {
                best = rule;
                bestValues = values;
            }
        }

        return best is null
            ? new RouteMatchResult(RouteMatchStatus.NotExposed)
            : new RouteMatchResult(RouteMatchStatus.Matched, best.Rule, segments, bestValues);
    }

    /// <summary>
    /// Découpe le chemin (déjà décodé par ASP.NET) en segments et rejette tout ce qui pourrait
    /// être interprété différemment par Prefect : segments vides, '.' / '..', '%' résiduel
    /// (ex. %2F non décodé), antislash, caractères de contrôle. Les espaces sont acceptés
    /// (noms de flux/déploiements) : chaque segment est ré-encodé avant transfert.
    /// </summary>
    internal static bool TryNormalize(string? path, out string[] segments)
    {
        segments = [];
        if (string.IsNullOrEmpty(path))
            return false;

        var trimmed = path.Trim('/');
        if (trimmed.Length == 0 || trimmed.Length > 2048)
            return false;

        var parts = trimmed.Split('/');
        foreach (var part in parts)
        {
            if (part.Length == 0 || part is "." or "..")
                return false;
            foreach (var c in part)
            {
                if (c is '%' or '\\' or '?' or '#' || char.IsControl(c))
                    return false;
            }
        }

        segments = parts;
        return true;
    }

    private sealed class CompiledRule
    {
        private readonly Segment[] _segments;

        private CompiledRule(RouteRule rule, Segment[] segments)
        {
            Rule = rule;
            _segments = segments;
            LiteralCount = segments.Count(s => s.Literal is not null);
        }

        public RouteRule Rule { get; }
        public int LiteralCount { get; }

        public static CompiledRule Compile(RouteRule rule)
        {
            if (!TryNormalize(rule.Template.Replace("{", "").Replace("}", "").Replace(":", ""), out _))
                throw new ArgumentException($"Template invalide : {rule.Template}");

            var segments = rule.Template.Trim('/').Split('/').Select(s =>
            {
                if (s.StartsWith('{') && s.EndsWith('}'))
                {
                    var inner = s[1..^1].Split(':', 2);
                    var constraint = inner.Length == 2 ? inner[1] : null;
                    if (constraint is not (null or "uuid"))
                        throw new ArgumentException($"Contrainte inconnue '{constraint}' dans {rule.Template}");
                    return new Segment(null, inner[0], constraint == "uuid");
                }
                return new Segment(s, null, false);
            }).ToArray();

            return new CompiledRule(rule, segments);
        }

        public bool TryMatch(string[] path, out Dictionary<string, string>? values)
        {
            values = null;
            if (path.Length != _segments.Length)
                return false;

            Dictionary<string, string>? captured = null;
            for (var i = 0; i < path.Length; i++)
            {
                var segment = _segments[i];
                if (segment.Literal is not null)
                {
                    // Prefect (Starlette) est sensible à la casse : on l'est aussi.
                    if (!string.Equals(segment.Literal, path[i], StringComparison.Ordinal))
                        return false;
                    continue;
                }

                if (segment.IsUuid && !Guid.TryParseExact(path[i], "D", out _))
                    return false;

                captured ??= new Dictionary<string, string>(StringComparer.Ordinal);
                captured[segment.Parameter!] = path[i];
            }

            values = captured ?? new Dictionary<string, string>(StringComparer.Ordinal);
            return true;
        }

        private sealed record Segment(string? Literal, string? Parameter, bool IsUuid);
    }
}
