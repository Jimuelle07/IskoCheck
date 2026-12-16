using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using Microsoft.Extensions.Time.Testing;

public class MetricsServiceTests
{
    private static readonly DateOnly Monday = new(2026, 11, 23);
    private static readonly ClockService Clock = new(new FakeTimeProvider());
    private static readonly SystemSettings Hours = new()
    {
        ServiceHoursStart = new TimeOnly(8, 0),
        ServiceHoursEnd = new TimeOnly(9, 0)
    };
    private static readonly ServiceWindow[] Windows =
    [
        new() { Id = 1, OfficeId = 10, IsActive = true },
        new() { Id = 2, OfficeId = 10, IsActive = true },
        new() { Id = 3, OfficeId = 20, IsActive = false }
    ];

    private static WeeklyMetrics Compute(
        UsageEvent[]? events = null, OfficeStatus[]? statuses = null) =>
        MetricsService.Compute(events ?? [], statuses ?? [], Windows, [10, 20], Hours,
            Monday, Monday.AddDays(6), Clock);

    private static OfficeStatus Post(int window, int day, int hour, int minute) => new()
    {
        ServiceWindowId = window,
        ServiceDate = Monday.AddDays(day),
        PostedAtUtc = Clock.ToUtc(Monday.AddDays(day).ToDateTime(new TimeOnly(hour, minute)))
    };

    private static UsageEvent Event(UsageEventType type, int day = 0, string device = "a", string? value = null) => new()
    {
        Type = type, ServiceDate = Monday.AddDays(day), DeviceHash = device, Value = value
    };

    [Test]
    public void Metrics_MedianStatusAge_ExcludesTicksWithoutSameDayPost()
    {
        var result = Compute(statuses:
        [
            Post(1, -1, 8, 0), // Outside-week post is excluded before sampling.
            Post(1, 0, 8, 10), // 08:15/08:30/08:45 ages: 5, 20, 35.
            Post(2, 0, 8, 40), // Only 08:45 qualifies: age 5.
            Post(1, 5, 8, 0), // Weekend ticks are excluded.
            Post(1, 7, 8, 0) // Outside the selected week.
        ]);

        // Sorted ages 5, 5, 20, 35; Tuesday has no post and must not inherit Monday's.
        Assert.That(result.MedianStatusAgeMinutes, Is.EqualTo(12.5));
    }

    [Test]
    public void Metrics_MedianStatusAge_UsesLatestPostIncludingExactTick()
    {
        var result = Compute(statuses: [Post(1, 0, 8, 30), Post(1, 0, 8, 15)]);
        // 08:15 => 0, 08:30 => 0 (new post), 08:45 => 15.
        Assert.That(result.MedianStatusAgeMinutes, Is.EqualTo(0.0));
    }

    [Test]
    public void Metrics_MedianStatusAge_IncludesServiceHoursStartTick()
    {
        var result = Compute(statuses: [Post(1, 0, 8, 0)]);
        // 08:00/08:15/08:30/08:45 ages: 0, 15, 30, 45.
        Assert.That(result.MedianStatusAgeMinutes, Is.EqualTo(22.5));
    }

    [Test]
    public void Metrics_UnknownWindowPosts_AreExcluded()
    {
        var result = Compute(statuses: [Post(999, 0, 8, 0)]);
        Assert.That(result.MedianStatusAgeMinutes, Is.Null);
        foreach (var office in result.OfficePostDays)
            Assert.That(office.PostDays, Is.EqualTo(0));
    }

    [Test]
    public void Metrics_HistorySurvivesWindowDeactivation()
    {
        var result = Compute(statuses: [Post(3, 0, 8, 30)]);
        Assert.That(result.MedianStatusAgeMinutes, Is.EqualTo(7.5));
        Assert.That(result.OfficePostDays.Single(o => o.OfficeId == 20).PostDays, Is.EqualTo(1));
    }

    [Test]
    public void Metrics_DecisionsChanged_CountsNonWent()
    {
        var result = Compute(events:
        [
            Event(UsageEventType.DecisionReported, value: "Went"),
            Event(UsageEventType.DecisionReported, value: "Went"),
            Event(UsageEventType.DecisionReported, value: "Went"),
            Event(UsageEventType.DecisionReported, value: "Went"),
            Event(UsageEventType.DecisionReported, value: "DidNotGo"),
            Event(UsageEventType.DecisionReported, value: "DidNotGo"),
            Event(UsageEventType.DecisionReported, day: 6, value: "WentLater"),
            Event(UsageEventType.BoardViewed, value: "DidNotGo"),
            Event(UsageEventType.DecisionReported, day: -1, value: "DidNotGo"),
            Event(UsageEventType.DecisionReported, day: 7, value: "DidNotGo")
        ]);

        Assert.That(result.Decisions.Went, Is.EqualTo(4));
        Assert.That(result.Decisions.DidNotGo, Is.EqualTo(2));
        Assert.That(result.Decisions.WentLater, Is.EqualTo(1));
        Assert.That(result.Decisions.Total, Is.EqualTo(7));
        Assert.That(result.Decisions.Changed, Is.EqualTo(3));
        Assert.That(result.Decisions.ChangedShare, Is.EqualTo(3.0 / 7));
        Assert.That(result.PreTripDecisionCount, Is.EqualTo(3));
    }

    [Test]
    public void Metrics_OfficePostDays_DividesByWeekdays()
    {
        var result = Compute(statuses:
        [
            Post(1, 0, 8, 0), Post(1, 0, 8, 15), Post(2, 0, 8, 30),
            Post(2, 2, 8, 0), Post(1, 4, 8, 0), Post(1, 5, 8, 0),
            Post(1, -1, 8, 0), Post(1, 7, 8, 0)
        ]);

        var office = result.OfficePostDays.Single(o => o.OfficeId == 10);
        Assert.That(office.PostDays, Is.EqualTo(3)); // Monday, Wednesday, Friday; Saturday is excluded.
        Assert.That(office.Weekdays, Is.EqualTo(5));
        Assert.That(office.Ratio, Is.EqualTo(0.6));
        Assert.That(result.OfficePostDays.Single(o => o.OfficeId == 20).Ratio, Is.EqualTo(0.0));
    }

    [Test]
    public void Metrics_EmptyWeek_ReturnsZerosAndNulls()
    {
        var result = Compute();
        Assert.That(result.PreTripDecisionCount, Is.EqualTo(0));
        Assert.That(result.CheckDayCount, Is.EqualTo(0));
        Assert.That(result.Decisions, Is.EqualTo(new DecisionCounts(0, 0, 0)));
        Assert.That(result.Decisions.ChangedShare, Is.Null);
        Assert.That(result.MedianStatusAgeMinutes, Is.Null);
        foreach (var office in result.OfficePostDays)
        {
            Assert.That(office.PostDays, Is.EqualTo(0));
            Assert.That(office.Ratio, Is.EqualTo(0.0));
        }
    }

    [Test]
    public void Metrics_CheckDays_CountsDistinctDeviceAndServiceDateAcrossViews()
    {
        var result = Compute(events:
        [
            Event(UsageEventType.BoardViewed), Event(UsageEventType.BoardViewed),
            Event(UsageEventType.MapViewed), Event(UsageEventType.WindowViewed),
            Event(UsageEventType.BoardViewed, day: 1),
            Event(UsageEventType.MapViewed, device: "b"),
            Event(UsageEventType.WindowViewed, day: 6),
            Event(UsageEventType.DecisionReported, device: "c", value: "Went"),
            Event(UsageEventType.BoardViewed, day: -1), Event(UsageEventType.BoardViewed, day: 7)
        ]);
        Assert.That(result.CheckDayCount, Is.EqualTo(4));
    }

    [TestCase(1, 7, "weekStart")]
    [TestCase(0, 5, "weekEnd")]
    [TestCase(0, 13, "weekEnd")]
    public void Metrics_InvalidWeek_IsRejected(int startDay, int endDay, string parameter)
    {
        var error = Assert.Throws<ArgumentException>(() => MetricsService.Compute(
            [], [], Windows, [10, 20], Hours, Monday.AddDays(startDay), Monday.AddDays(endDay), Clock));
        Assert.That(error!.ParamName, Is.EqualTo(parameter));
    }
}
