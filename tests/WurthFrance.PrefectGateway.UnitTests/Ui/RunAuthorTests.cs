using WurthFrance.PrefectGateway.Core.Identity;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class RunAuthorTests
{
    private static FlowRun Run(List<string>? tags = null, RunCreator? createdBy = null, bool? autoScheduled = null) =>
        new(Guid.NewGuid(), "run", Guid.NewGuid(), "COMPLETED", "Completed", null, null,
            Tags: tags, CreatedBy: createdBy, AutoScheduled: autoScheduled);

    [Fact]
    public void Gateway_user_is_recognized_in_created_by()
    {
        var createdBy = new RunCreator(PrefectCreator.IdFor(@"WURTH\hélène"), "AUTOMATION", @"WURTH\hélène");

        var author = RunAuthor.Describe(Run(tags: ["gw-user:autre"], createdBy: createdBy));

        Assert.Equal(RunAuthor.Kind.User, author!.Kind);
        Assert.Equal(@"WURTH\hélène", author.Label);
    }

    [Fact]
    public void Gateway_user_tag_of_older_runs_gives_the_user()
    {
        var author = RunAuthor.Describe(Run(tags: ["sftp", "gw-user:gautier"]));

        Assert.Equal(RunAuthor.Kind.User, author!.Kind);
        Assert.Equal("gautier", author.Label);
    }

    [Fact]
    public void Gateway_user_tag_wins_over_prefect_origin()
    {
        var author = RunAuthor.Describe(Run(tags: ["gw-user:gautier"], createdBy: new(null, "SCHEDULE", "CronSchedule")));

        Assert.Equal("gautier", author!.Label);
    }

    [Fact]
    public void Schedule_is_recognized_from_created_by_or_auto_scheduled()
    {
        Assert.Equal(RunAuthor.Kind.Schedule, RunAuthor.Describe(Run(createdBy: new(Guid.NewGuid(), "SCHEDULE", "CronSchedule")))!.Kind);
        Assert.Equal(RunAuthor.Kind.Schedule, RunAuthor.Describe(Run(tags: ["auto-scheduled"], autoScheduled: true))!.Kind);
    }

    [Fact]
    public void Automation_shows_its_name_in_the_detail()
    {
        var author = RunAuthor.Describe(Run(createdBy: new(Guid.NewGuid(), "AUTOMATION", "Relance nocturne")));

        Assert.Equal(RunAuthor.Kind.Automation, author!.Kind);
        Assert.Contains("Relance nocturne", author.Detail);
    }

    [Fact]
    public void Run_created_outside_the_gateway_has_no_known_author()
    {
        Assert.Null(RunAuthor.Describe(Run(tags: ["sftp"])));
        Assert.Null(RunAuthor.Describe(Run(tags: ["gw-user:"])));
    }
}
