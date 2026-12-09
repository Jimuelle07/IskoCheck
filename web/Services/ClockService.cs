namespace IskoCheck.Web.Services;

/// <summary>
/// The single place that answers "what is today's date in Manila" and
/// "what does this UTC instant look like in Manila time". Wraps an injected
/// TimeProvider so production uses the system clock and tests use
/// FakeTimeProvider. Never reads the machine clock or the host's local
/// time zone directly.
/// </summary>

public class ClockService
{
    private const string ManilaTimeZoneId = "Asia/Manila";

    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _manila;

    public ClockService(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _manila = ResolveManilaTimeZone();
    }

    /// <summary>The current calendar date in Asia/Manila (the service day).</summary>
    public DateOnly Today()
    {
        var manilaNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _manila);
        return DateOnly.FromDateTime(manilaNow.DateTime);
    }

    /// <summary>Converts a UTC instant to Manila wall-clock time.</summary>
    public DateTime ToManila(DateTime utc)
    {
        if (utc.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException(
                "Expected a UTC DateTime, but received a Local one.", nameof(utc));
        }

        var asUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(asUtc, _manila);
    }

    public DateTime ToUtc(DateTime manilaTime)
    {
        var unspecified = DateTime.SpecifyKind(manilaTime, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(unspecified, _manila);
    }

    private static TimeZoneInfo ResolveManilaTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(ManilaTimeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException(
                $"Time zone '{ManilaTimeZoneId}' could not be resolved on this host. " +
                "Install the IANA time zone data (tzdata) or ICU support.", ex);
        }
    }
}