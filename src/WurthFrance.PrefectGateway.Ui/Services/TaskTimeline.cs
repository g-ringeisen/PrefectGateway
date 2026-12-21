namespace WurthFrance.PrefectGateway.Ui.Services;

/// <summary>
/// Chronologie des tâches d'un run (page de détail d'un run) : une ligne par tâche, placée sur l'échelle de temps
/// de la tentative affichée. Au-delà de <see cref="GroupThreshold"/> tâches, celles de même clé sont regroupées.
/// </summary>
public sealed record TaskTimeline(
    IReadOnlyList<TaskTimeline.Row> Rows,
    IReadOnlyList<int> Attempts,
    int Attempt,
    DateTimeOffset? Start,
    DateTimeOffset? End,
    IReadOnlyList<TaskRun> Tasks)
{
    /// <summary>Nombre maximal de tâches chargées dans la page.</summary>
    public const int MaxTasks = 1_000;

    public const int GroupThreshold = 10;

    /// <summary>
    /// Ligne : une tâche, ou un groupe de tâches (<see cref="Children"/> non vide). <see cref="Left"/> et <see cref="Width"/> :
    /// position de la barre, en pourcentage de l'échelle ; null si la tâche n'a pas démarré.
    /// </summary>
    public sealed record Row(
        string Key,
        string Label,
        string? StateType,
        string? StateName,
        DateTimeOffset? Start,
        double? Seconds,
        double? Left,
        double? Width,
        IReadOnlyList<Guid> TaskIds,
        IReadOnlyList<Row> Children);

    /// <summary>
    /// Construit la chronologie d'une tentative (null ou inconnue : la dernière).
    /// <paramref name="end"/> : fin du run, ou maintenant s'il est en cours ; borne les tâches sans date de fin.
    /// </summary>
    public static TaskTimeline Build(IReadOnlyList<TaskRun> tasks, int? attempt, DateTimeOffset end)
    {
        // Première date connue de chaque tentative : sert à y rattacher les tâches qui n'ont pas démarré,
        // auxquelles Prefect ne donne pas encore de numéro de tentative.
        var starts = tasks.Where(t => t.FlowRunRunCount > 0)
            .GroupBy(t => t.FlowRunRunCount!.Value)
            .ToDictionary(g => g.Key, g => g.Min(Date));
        var attempts = starts.Count > 0 ? starts.Keys.Order().ToList() : [1];

        int AttemptOf(TaskRun task) =>
            task.FlowRunRunCount is > 0 and var known ? known
            : attempts.LastOrDefault(a => starts.TryGetValue(a, out var start) && start <= Date(task), attempts[0]);

        var shown = attempt is { } wanted && attempts.Contains(wanted) ? wanted : attempts[^1];
        var selected = tasks.Where(t => AttemptOf(t) == shown).OrderBy(Date).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();

        // Une tâche restée sans fin dans une tentative passée s'arrête au plus tard au début de la suivante.
        if (attempts.FirstOrDefault(a => a > shown) is > 0 and var next && starts[next] < end)
            end = starts[next];

        DateTimeOffset EndOf(TaskRun task) =>
            task.EndTime ?? (end > task.StartTime!.Value ? end : task.StartTime.Value);

        var started = selected.Where(t => t.StartTime is not null).ToList();
        DateTimeOffset? from = started.Count > 0 ? started.Min(t => t.StartTime!.Value) : null;
        DateTimeOffset? to = started.Count > 0 ? started.Max(EndOf) : null;
        var scale = from is null ? 0 : (to!.Value - from.Value).TotalSeconds;

        Row ToRow(string key, string label, string? stateType, string? stateName, IReadOnlyList<TaskRun> members, IReadOnlyList<Row> children)
        {
            var ids = members.Select(t => t.Id).ToList();
            var begun = members.Where(t => t.StartTime is not null).ToList();
            if (begun.Count == 0)
                return new Row(key, label, stateType, stateName, null, null, null, null, ids, children);
            var start = begun.Min(t => t.StartTime!.Value);
            var seconds = Math.Max(0, (begun.Max(EndOf) - start).TotalSeconds);
            var left = scale > 0 ? (start - from!.Value).TotalSeconds / scale * 100 : 0;
            var width = scale > 0 ? seconds / scale * 100 : 100;
            return new Row(key, label, stateType, stateName, start, seconds, left, width, ids, children);
        }

        Row TaskRow(TaskRun task) => ToRow($"task:{task.Id}", task.Name, task.StateType, task.StateName, [task], []);

        var rows = selected.Count <= GroupThreshold
            ? selected.Select(TaskRow).ToList()
            : selected.GroupBy(t => t.TaskKey ?? t.Name).Select(g =>
            {
                var members = g.ToList();
                return members.Count == 1
                    ? TaskRow(members[0])
                    : ToRow($"group:{g.Key}", GroupLabel(members), GroupState(members), null, members, members.Select(TaskRow).ToList());
            }).ToList();

        return new TaskTimeline(rows, attempts, shown, from, to, selected);
    }

    /// <summary>Ligne (tâche ou groupe) de cette clé, y compris dans un groupe ; null si elle n'existe pas.</summary>
    public Row? Find(string? key) =>
        key is null ? null : Rows.SelectMany(r => r.Children.Prepend(r)).FirstOrDefault(r => r.Key == key);

    /// <summary>« 12 tâches · 9 terminées · 1 en cours · 2 en échec ».</summary>
    public string Summary => Describe(Tasks);

    /// <summary>Tâches en échec parmi celles d'une ligne.</summary>
    public int FailedIn(Row row)
    {
        var ids = row.TaskIds.ToHashSet();
        return Tasks.Count(t => ids.Contains(t.Id) && IsFailed(t));
    }

    private static string Describe(IReadOnlyList<TaskRun> tasks)
    {
        var parts = new List<string> { Count(tasks.Count, "tâche", "tâches") };
        void Add(int count, string one, string many)
        {
            if (count > 0)
                parts.Add(Count(count, one, many));
        }
        var completed = tasks.Count(t => t.StateType == "COMPLETED");
        var running = tasks.Count(t => t.StateType == "RUNNING");
        var failed = tasks.Count(IsFailed);
        var cancelled = tasks.Count(t => t.StateType is "CANCELLED" or "CANCELLING");
        Add(completed, "terminée", "terminées");
        Add(running, "en cours", "en cours");
        Add(failed, "en échec", "en échec");
        Add(cancelled, "annulée", "annulées");
        Add(tasks.Count - completed - running - failed - cancelled, "en attente", "en attente");
        return string.Join(" · ", parts);
    }

    private static string Count(int count, string one, string many) => $"{count} {(count > 1 ? many : one)}";

    private static bool IsFailed(TaskRun task) => task.StateType is "FAILED" or "CRASHED";

    private static DateTimeOffset Date(TaskRun task) => task.StartTime ?? task.ExpectedStartTime ?? DateTimeOffset.MaxValue;

    /// <summary>État d'un groupe : le plus marquant de ses tâches (un échec se voit sans déplier).</summary>
    private static string? GroupState(IReadOnlyList<TaskRun> tasks)
    {
        string[] order = ["FAILED", "CRASHED", "RUNNING", "CANCELLING", "CANCELLED", "PAUSED", "PENDING", "SCHEDULED", "COMPLETED"];
        return order.FirstOrDefault(state => tasks.Any(t => t.StateType == state));
    }

    /// <summary>Nom commun des tâches, sans le suffixe que Prefect ajoute (« extract-3f2 », « extract-0 » → « extract »).</summary>
    private static string GroupLabel(IReadOnlyList<TaskRun> tasks)
    {
        var names = tasks.Select(BaseName).Distinct().Take(2).ToList();
        if (names.Count == 1)
            return names[0];
        // Noms personnalisés (task_run_name) : clé de la tâche, sans l'empreinte finale de Prefect.
        var key = tasks[0].TaskKey ?? tasks[0].Name;
        var dash = key.LastIndexOf('-');
        return dash > 0 && key.Length - dash == 9 && key[(dash + 1)..].All(char.IsAsciiHexDigit) ? key[..dash] : key;
    }

    private static string BaseName(TaskRun task)
    {
        var dash = task.Name.LastIndexOf('-');
        return dash > 0 && dash < task.Name.Length - 1 && task.DynamicKey?.StartsWith(task.Name[(dash + 1)..], StringComparison.Ordinal) == true
            ? task.Name[..dash]
            : task.Name;
    }
}
