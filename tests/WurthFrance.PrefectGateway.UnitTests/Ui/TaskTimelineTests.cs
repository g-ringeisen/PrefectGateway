using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class TaskTimelineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 7, 0, 0, TimeSpan.Zero);

    /// <summary>Tâche démarrée à T0 + <paramref name="start"/> s ; sans <paramref name="end"/>, elle n'est pas finie.</summary>
    private static TaskRun Task(string name, double start, double? end, string state = "COMPLETED", int attempt = 1, string? key = null, string? dynamicKey = null) =>
        new(Guid.NewGuid(), name, key ?? name, dynamicKey, state, null, T0.AddSeconds(start),
            end is { } e ? T0.AddSeconds(e) : null, T0.AddSeconds(start), attempt);

    private static TaskRun Pending(string name, double expected) =>
        new(Guid.NewGuid(), name, name, null, "PENDING", null, null, null, T0.AddSeconds(expected), 0);

    [Fact]
    public void Bars_are_placed_on_the_scale_of_the_tasks()
    {
        var timeline = TaskTimeline.Build([Task("load", 8, 10, "FAILED"), Task("extract", 0, 8)], null, T0.AddMinutes(5));

        Assert.Equal(["extract", "load"], timeline.Rows.Select(r => r.Label));
        Assert.Equal((0d, 80d, 8d), (timeline.Rows[0].Left!.Value, timeline.Rows[0].Width!.Value, timeline.Rows[0].Seconds!.Value));
        Assert.Equal((80d, 20d, 2d), (timeline.Rows[1].Left!.Value, timeline.Rows[1].Width!.Value, timeline.Rows[1].Seconds!.Value));
        Assert.Equal("2 tâches · 1 terminée · 1 en échec", timeline.Summary);
    }

    [Fact]
    public void Running_task_extends_to_now_and_pending_task_has_no_bar()
    {
        var timeline = TaskTimeline.Build([Task("extract", 0, 5), Task("load", 5, null, "RUNNING"), Pending("notify", 6)], null, T0.AddSeconds(20));

        Assert.Equal(15, timeline.Rows[1].Seconds);
        Assert.Equal(100, timeline.Rows[1].Left + timeline.Rows[1].Width);
        Assert.Null(timeline.Rows[2].Left);
        Assert.Equal("3 tâches · 1 terminée · 1 en cours · 1 en attente", timeline.Summary);
    }

    [Fact]
    public void Instant_tasks_do_not_divide_by_zero()
    {
        var row = Assert.Single(TaskTimeline.Build([Task("noop", 0, 0)], null, T0).Rows);

        Assert.Equal((0d, 100d), (row.Left!.Value, row.Width!.Value));
    }

    [Fact]
    public void Latest_attempt_is_shown_by_default_with_its_pending_tasks()
    {
        TaskRun[] tasks = [Task("first", 0, null, "RUNNING"), Task("second", 100, 110, attempt: 2), Pending("next", 111)];

        var latest = TaskTimeline.Build(tasks, null, T0.AddSeconds(120));
        Assert.Equal([1, 2], latest.Attempts);
        Assert.Equal(["second", "next"], latest.Rows.Select(r => r.Label));

        // Tentative précédente : sa tâche sans fin s'arrête au début de la suivante.
        var first = TaskTimeline.Build(tasks, 1, T0.AddSeconds(120));
        Assert.Equal(100, Assert.Single(first.Rows).Seconds);
        Assert.Equal(2, TaskTimeline.Build(tasks, 9, T0).Attempt);
    }

    [Fact]
    public void Many_tasks_are_grouped_by_key_and_a_failure_shows_on_the_group()
    {
        var extracts = Enumerable.Range(0, TaskTimeline.GroupThreshold)
            .Select(i => Task($"extract-{i}", i, i + 1, i == 3 ? "FAILED" : "COMPLETED", key: "extract-0123abcd", dynamicKey: $"{i}"))
            .ToList();
        var load = Task("load-9f1", 10, 20, key: "load-89abcdef", dynamicKey: "9f1c");

        Assert.Equal(TaskTimeline.GroupThreshold, TaskTimeline.Build(extracts, null, T0).Rows.Count);

        var timeline = TaskTimeline.Build([.. extracts, load], null, T0.AddMinutes(1));
        Assert.Equal(["extract", "load-9f1"], timeline.Rows.Select(r => r.Label));
        var group = timeline.Rows[0];
        Assert.Equal("FAILED", group.StateType);
        Assert.Equal((10, 10, 1), (group.Children.Count, group.TaskIds.Count, timeline.FailedIn(group)));
        Assert.Equal((0d, 50d), (group.Left!.Value, group.Width!.Value));

        // Une tâche choisie avant le regroupement reste trouvée dans son groupe.
        Assert.Equal("extract-3", timeline.Find($"task:{extracts[3].Id}")!.Label);
        Assert.Null(timeline.Find("task:inconnue"));
    }

    [Fact]
    public void Group_with_custom_names_uses_the_task_key()
    {
        var tasks = Enumerable.Range(0, 11).Select(i => Task($"Fichier {i}", i, i + 1, key: "copy_file-aab5df1c", dynamicKey: $"{i}"));

        Assert.Equal("copy_file", Assert.Single(TaskTimeline.Build([.. tasks], null, T0).Rows).Label);
    }

    [Fact]
    public void No_task_gives_an_empty_timeline() => Assert.Empty(TaskTimeline.Build([], null, T0).Rows);

    [Theory]
    [InlineData(0, "< 1 ms")]
    [InlineData(0.027, "27 ms")]
    [InlineData(0.9999, "1,0 s")]
    [InlineData(1.24, "1,2 s")]
    [InlineData(10.1, "10 s")]
    [InlineData(185, "3 min 05 s")]
    public void Task_duration_format(double seconds, string expected) => Assert.Equal(expected, Formatting.FormatTaskDuration(seconds));
}
