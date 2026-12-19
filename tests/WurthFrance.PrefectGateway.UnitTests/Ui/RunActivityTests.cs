using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class RunActivityTests
{
    private static FlowRun Run(string name, string state, double seconds, double? estimated = null) =>
        new(Guid.NewGuid(), name, Guid.NewGuid(), state, state, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            TotalRunTime: seconds, EstimatedRunTime: estimated);

    [Fact]
    public void Runs_go_oldest_to_newest_after_empty_slots()
    {
        var newest = Run("newest", "COMPLETED", 10);
        var oldest = Run("oldest", "FAILED", 5);

        var bars = RunActivity.Build([newest, oldest], barCount: 4);

        Assert.Equal(4, bars.Count);
        Assert.Null(bars[0].Run);
        Assert.Null(bars[1].Run);
        Assert.Same(oldest, bars[2].Run);
        Assert.Same(newest, bars[3].Run);
    }

    [Fact]
    public void Height_is_relative_to_the_longest_run()
    {
        var bars = RunActivity.Build([Run("a", "COMPLETED", 10), Run("b", "COMPLETED", 5), Run("c", "FAILED", 0)], barCount: 3);

        Assert.Equal([0, 0.5, 1], bars.Select(b => b.Height));
    }

    [Fact]
    public void Only_the_most_recent_runs_are_kept()
    {
        var runs = Enumerable.Range(0, 12).Select(i => Run($"r{i}", "COMPLETED", 1)).ToList();

        var bars = RunActivity.Build(runs, barCount: 10);

        Assert.Equal("r9", bars[0].Run!.Name);
        Assert.Equal("r0", bars[^1].Run!.Name);
    }

    [Fact]
    public void Running_run_uses_the_estimated_elapsed_time()
    {
        Assert.Equal(42, RunActivity.Duration(Run("r", "RUNNING", 0, estimated: 42)));
        Assert.Equal(3, RunActivity.Duration(Run("c", "COMPLETED", 3, estimated: 42)));
    }

    [Fact]
    public void No_runs_gives_only_empty_slots()
    {
        Assert.All(RunActivity.Build([], barCount: 5), b => Assert.Null(b.Run));
    }
}
