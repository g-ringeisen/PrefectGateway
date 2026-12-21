using WurthFrance.PrefectGateway.Ui.Services;

namespace WurthFrance.PrefectGateway.UnitTests.Ui;

public class RunPeriodTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 30, 15, TimeSpan.Zero); // 10:30:15 à Paris

    [Theory]
    [InlineData("24h", "24 dernières heures", "sur les 24 dernières heures")]
    [InlineData("1h", "Dernière heure", "sur la dernière heure")]
    [InlineData("1d", "Dernier jour", "sur le dernier jour")]
    [InlineData("next-3d", "3 prochains jours", "sur les 3 prochains jours")]
    [InlineData("today", "Aujourd'hui", "aujourd'hui")]
    [InlineData("all", "Toutes les dates", "au total")]
    [InlineData("around-20261221T090000Z-15m", "21/12/2026 10:00 ± 15 min", "autour du 21/12/2026 10:00 ± 15 min")]
    [InlineData("20261218T230000Z-20261219T230000Z", "19/12/2026", "le 19/12/2026")]
    [InlineData("20261218T230000Z-20261220T230000Z", "19/12/2026 – 20/12/2026", "du 19/12/2026 au 20/12/2026")]
    [InlineData("20261219T080000Z-20261219T100000Z", "19/12/2026 09:00 – 11:00", "le 19/12/2026 de 09:00 à 11:00")]
    [InlineData("20261219T080000Z-20261220T100000Z", "19/12/2026 09:00 – 20/12/2026 11:00", "du 19/12/2026 09:00 au 20/12/2026 11:00")]
    public void Url_key_round_trips_and_has_labels(string key, string label, string phrase)
    {
        var period = RunPeriod.Parse(key)!;

        Assert.Equal(key, period.Key);
        Assert.Equal(label, period.Label(Paris));
        Assert.Equal(phrase, period.Phrase(Paris));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bogus")]
    [InlineData("0h")]
    [InlineData("99999d")]
    [InlineData("7x")]
    [InlineData("around-20261399T000000Z-5m")]
    [InlineData("20261220T000000Z-20261219T000000Z")] // à l'envers
    [InlineData("00260101T000000Z-20261219T000000Z")] // an 26
    public void Unreadable_key_is_ignored(string? key) => Assert.Null(RunPeriod.Parse(key));

    [Theory]
    [InlineData("24h", "2026-12-20T09:30:15", "2026-12-21T09:30:15")]
    [InlineData("next-1w", "2026-12-21T09:30:15", "2026-12-28T09:30:15")]
    [InlineData("today", "2026-12-20T23:00:00", "2026-12-21T23:00:00")] // journée de Paris
    [InlineData("around-20261221T090000Z-2h", "2026-12-21T07:00:00", "2026-12-21T11:00:00")]
    public void Window_depends_on_now_and_zone(string key, string after, string before)
    {
        var window = RunPeriod.Parse(key)!.Window(Now, Paris);

        Assert.Equal(after, window.After!.Value.UtcDateTime.ToString("s"));
        Assert.Equal(before, window.Before!.Value.UtcDateTime.ToString("s"));
    }

    [Theory]
    [InlineData("24h", -1, "20261219T093015Z-20261220T093015Z")]
    [InlineData("20261219T093015Z-20261220T093015Z", 1, "20261220T093015Z-20261221T093015Z")]
    [InlineData("today", -1, "20261219T230000Z-20261220T230000Z")]
    [InlineData("20261023T220000Z-20261024T220000Z", 1, "20261024T220000Z-20261025T230000Z")] // jour de 25 h : passage à l'heure d'hiver
    public void Arrows_go_to_the_neighbouring_period(string key, int direction, string expected) =>
        Assert.Equal(expected, RunPeriod.Parse(key)!.Shift(direction, Now, Paris)!.Key);

    [Fact]
    public void All_dates_has_no_neighbour() => Assert.Null(RunPeriod.All.Shift(1, Now, Paris));

    [Theory]
    [InlineData("", "1m 1h 1d 1w next-1m next-1h next-1d next-1w")]
    [InlineData("3", "3m 3h 3d 3w next-3m next-3h next-3d next-3w")]
    [InlineData("3h", "3h next-3h")]
    [InlineData("- 15 min", "15m")]
    [InlineData("+2 j", "next-2d")]
    [InlineData("1 sem.", "1w next-1w")]
    [InlineData("0h", "")]
    [InlineData("demain", "")]
    public void Typed_duration_suggests_periods(string text, string expected) =>
        Assert.Equal(expected, string.Join(' ', RunPeriod.Suggest(text).Select(p => p.Key)));

    [Fact]
    public void Dashboard_shows_upcoming_runs_only_when_asked()
    {
        var query = new RunQuery("", [], [], [], RunPeriod.Today, null, RunQuery.DefaultSort, 1, 10) { Zone = Paris, UpcomingOnlyIfScheduled = true };

        Assert.StartsWith("2026-12-21T09:30:15", Before(query));
        Assert.StartsWith("2026-12-21T23:00:00", Before(query with { Statuses = [RunStatus.ScheduledKey] }));
        Assert.StartsWith("2026-12-21T23:00:00", Before(query with { UpcomingOnlyIfScheduled = false }));
    }

    private static string Before(RunQuery query) =>
        query.ToFilterBody(Now)["flow_runs"]!["expected_start_time"]!["before_"]!.GetValue<string>();
}
