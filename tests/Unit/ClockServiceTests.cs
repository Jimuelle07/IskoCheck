using IskoCheck.Web.Services;
using Microsoft.Extensions.Time.Testing;

public class ClockServiceTests
{
    private static (ClockService Clock, FakeTimeProvider Time) Create(DateTimeOffset utcNow)
    {
        var time = new FakeTimeProvider(utcNow);
        return (new ClockService(time), time);
    }

    [Test]
    public void Today_just_before_manila_midnight_is_still_the_same_day()
    {
        // 15:59:59 UTC = 23:59:59 in Manila
        var (clock, _) = Create(new DateTimeOffset(2026, 11, 23, 15, 59, 59, TimeSpan.Zero));

        Assert.That(clock.Today(), Is.EqualTo(new DateOnly(2026, 11, 23)));
    }

    [Test]
    public void Today_at_manila_midnight_is_the_next_day()
    {
        // 16:00:00 UTC = 00:00:00 the next day in Manila
        var (clock, _) = Create(new DateTimeOffset(2026, 11, 23, 16, 0, 0, TimeSpan.Zero));

        Assert.That(clock.Today(), Is.EqualTo(new DateOnly(2026, 11, 24)));
    }

    [Test]
    public void Service_day_advances_at_1600_utc()
    {
        var (clock, time) = Create(new DateTimeOffset(2026, 11, 23, 15, 59, 0, TimeSpan.Zero));
        Assert.That(clock.Today(), Is.EqualTo(new DateOnly(2026, 11, 23)));

        time.Advance(TimeSpan.FromMinutes(1)); // now 16:00 UTC

        Assert.That(clock.Today(), Is.EqualTo(new DateOnly(2026, 11, 24)));
    }

    [Test]
    public void ToManila_adds_eight_hours_across_the_midnight_boundary()
    {
        var (clock, _) = Create(new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero));

        var before = clock.ToManila(new DateTime(2026, 11, 23, 15, 59, 59, DateTimeKind.Utc));
        var after = clock.ToManila(new DateTime(2026, 11, 23, 16, 0, 0, DateTimeKind.Utc));

        Assert.That(before, Is.EqualTo(new DateTime(2026, 11, 23, 23, 59, 59)));
        Assert.That(after, Is.EqualTo(new DateTime(2026, 11, 24, 0, 0, 0)));
    }

    [Test]
    public void ToManila_rejects_local_datetimes()
    {
        var (clock, _) = Create(new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero));

        Assert.Throws<ArgumentException>(() =>
            clock.ToManila(new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Local)));
    }
}