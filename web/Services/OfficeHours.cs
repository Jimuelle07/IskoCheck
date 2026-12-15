using System.Globalization;
using System.Text.RegularExpressions;

namespace IskoCheck.Web.Services;

// Office hours are admin-entered text such as "Tue–Sat, 8:00 AM–5:00 PM" or "8:00 AM–5:00 PM".
public static partial class OfficeHours
{
    /// <summary>
    /// Parses "[Day[–Day], ]h:mm AM–h:mm PM". <paramref name="days"/> is null when the text names no days,
    /// meaning every day. Returns false for any other text.
    /// </summary>
    public static bool TryParse(string text, out HashSet<DayOfWeek>? days, out TimeOnly opensAt, out TimeOnly closesAt)
    {
        days = null;
        opensAt = default;
        closesAt = default;

        var parts = text.Split(',', 2, StringSplitOptions.TrimEntries);
        var timeMatch = TimeRange().Match(parts.Length == 2 ? parts[1] : parts[0]);
        if (!timeMatch.Success
            || !TimeOnly.TryParseExact(timeMatch.Groups[1].Value, "h:mm tt", CultureInfo.InvariantCulture, DateTimeStyles.None, out opensAt)
            || !TimeOnly.TryParseExact(timeMatch.Groups[2].Value, "h:mm tt", CultureInfo.InvariantCulture, DateTimeStyles.None, out closesAt))
        {
            return false;
        }

        if (parts.Length == 1)
        {
            return true;
        }

        var dayMatch = DayRange().Match(parts[0]);
        if (!dayMatch.Success)
        {
            return false;
        }

        var start = ParseDay(dayMatch.Groups[1].Value);
        var end = dayMatch.Groups[2].Success ? ParseDay(dayMatch.Groups[2].Value) : start;
        days = [];
        for (var day = start; ; day = (DayOfWeek)(((int)day + 1) % 7))
        {
            days.Add(day);
            if (day == end)
            {
                break;
            }
        }

        return true;
    }

    /// <summary>
    /// The days the office serves as space-separated <see cref="DayOfWeek"/> numbers (Sunday = 0),
    /// for the client's week strip; null when the text cannot be parsed.
    /// </summary>
    public static string? OpenDays(string text) =>
        TryParse(text, out var days, out _, out _)
            ? string.Join(' ', Enum.GetValues<DayOfWeek>().Where(day => days is null || days.Contains(day)).Select(day => (int)day))
            : null;

    private static DayOfWeek ParseDay(string day) => day.ToLowerInvariant() switch
    {
        "mon" => DayOfWeek.Monday,
        "tue" => DayOfWeek.Tuesday,
        "wed" => DayOfWeek.Wednesday,
        "thu" => DayOfWeek.Thursday,
        "fri" => DayOfWeek.Friday,
        "sat" => DayOfWeek.Saturday,
        "sun" => DayOfWeek.Sunday,
        _ => throw new ArgumentOutOfRangeException(nameof(day))
    };

    [GeneratedRegex(@"^(\d{1,2}:\d{2}\s+[AP]M)\s*[-–]\s*(\d{1,2}:\d{2}\s+[AP]M)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimeRange();

    [GeneratedRegex(@"^(Mon|Tue|Wed|Thu|Fri|Sat|Sun)(?:\s*[-–]\s*(Mon|Tue|Wed|Thu|Fri|Sat|Sun))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DayRange();
}
