using System.Text.Json.Nodes;
using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class FormattingTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Run_date_is_relative_within_24_hours()
    {
        Assert.Equal("il y a 12 minutes", Formatting.FormatRunDate(Now.AddMinutes(-12), Now, Paris));
        Assert.Equal("dans 1 heure", Formatting.FormatRunDate(Now.AddHours(1), Now, Paris));
    }

    [Fact]
    public void Run_date_is_absolute_beyond_24_hours_in_the_browser_time_zone()
    {
        var date = new DateTimeOffset(2026, 12, 1, 2, 12, 0, TimeSpan.Zero);

        Assert.Equal("01/12/2026 03:12", Formatting.FormatRunDate(date, Now, Paris));
    }

    [Fact]
    public void Missing_run_date_is_empty()
    {
        Assert.Equal("", Formatting.FormatRunDate(null, Now, Paris));
        Assert.Equal("", Formatting.FormatFullDate(null, Paris));
    }

    private static DeploymentSchedule Schedule(string json, bool active = true) =>
        new(active, JsonNode.Parse(json)!.AsObject());

    [Fact]
    public void Cron_is_described_in_french()
    {
        Assert.Contains("03:00", Formatting.DescribeSchedules([Schedule("""{ "cron": "0 3 * * *" }""")]));
    }

    [Fact]
    public void Interval_is_described()
    {
        Assert.Equal("Toutes les 1 h", Formatting.DescribeSchedules([Schedule("""{ "interval": 3600.0 }""")]));
        Assert.Equal("Toutes les 15 min (+1)",
            Formatting.DescribeSchedules([Schedule("""{ "interval": 900 }"""), Schedule("""{ "rrule": "FREQ=DAILY" }""")]));
    }

    [Fact]
    public void Inactive_schedules_are_ignored()
    {
        Assert.Equal("Manuel", Formatting.DescribeSchedules([Schedule("""{ "cron": "0 3 * * *" }""", active: false)]));
        Assert.Equal("Manuel", Formatting.DescribeSchedules([]));
        Assert.Equal("Manuel", Formatting.DescribeSchedules(null));
    }

    [Theory]
    [InlineData(45.4, "45 s")]
    [InlineData(185.0, "3 min 05 s")]
    [InlineData(7620.0, "2 h 07 min")]
    [InlineData(null, "")]
    public void Durations_are_short_and_readable(double? seconds, string expected)
    {
        Assert.Equal(expected, Formatting.FormatDuration(seconds));
    }
}
