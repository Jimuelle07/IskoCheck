using System.Globalization;
using System.Text.RegularExpressions;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.Services;

public class StatusResolver
{
    private const string OfficeSourcePrefix = "Official office \u00B7 ";
    private const string SuspendedLabel = "Suspended (official)";
    private const string OfficialSuspensionSourceLine = "Official suspension";
    private const string UnconfirmedLabel = "Unconfirmed today";
    private const string LastPostPrefix = "Last official post ";
    private const string NoPostText = "No official post yet";
    private const string WaitingFirstText = "Waiting for the office’s first update today";
    private const string WaitingFreshText = "Waiting for a fresh update from the office";
    private const string OpensAtPrefix = "Office updates usually start at ";

    private readonly ClockService _clock;

    public StatusResolver(ClockService clock)
    {
        _clock = clock;
    }

    public static bool IsActiveAt(Suspension suspension, DateTime nowUtc) =>
        suspension.StartsAtUtc <= nowUtc && suspension.EndsAtUtc > nowUtc;

    public static Suspension? FindActive(IEnumerable<Suspension> suspensions, DateTime nowUtc) =>
        suspensions
            .Where(s => IsActiveAt(s, nowUtc))
            .OrderByDescending(s => s.PublishedAtUtc)
            .ThenByDescending(s => s.Id)
            .FirstOrDefault();

    public WindowStatusView Resolve(
        ServiceWindow window,
        OfficeStatus? latest,
        Suspension? active,
        QueueReport? latestReport,
        int reportsToday,
        DateTime nowUtc,
        SystemSettings settings)
    {
        var today = _clock.Today();
        var threshold = TimeSpan.FromMinutes(settings.StalenessThresholdMinutes);
        var student = BuildStudentBlock(latestReport, reportsToday, today, threshold, nowUtc);

        if (active is not null && IsActiveAt(active, nowUtc))
        {
            var suspensionAge = FormatAge(active.PublishedAtUtc, today, nowUtc);

            return new WindowStatusView
            {
                WindowId = window.Id,
                WindowName = window.Name,
                State = DisplayState.Suspended,
                Label = SuspendedLabel,
                SourceLine = OfficialSuspensionSourceLine,
                AgeText = suspensionAge,
                Note = null,
                CutoffReached = false,
                OutsideServiceHours = IsOutsideServiceHours(window, nowUtc, settings),
                ServiceHours = FormatServiceHours(window, settings),
                SuspensionBanner = new SuspensionBannerView
                {
                    Key = active.ExternalId,
                    Title = active.Title,
                    Type = active.Type,
                    SourceKind = active.SourceKind,
                    SourceUrl = active.SourceUrl,
                    AgeText = suspensionAge
                },
                StudentReport = active.ExternalId.StartsWith(DemoDataService.TyphoonExternalIdPrefix, StringComparison.Ordinal)
                    ? new StudentReportView { Hidden = true }
                    : WithConflict(student, latestReport, active.StartsAtUtc, StudentReportView.DuringSuspensionText)
            };
        }

        if (latest is not null
            && latest.ServiceDate == today
            && nowUtc - latest.PostedAtUtc <= threshold)
        {
            var state = ToDisplayState(latest.State);

            return new WindowStatusView
            {
                WindowId = window.Id,
                WindowName = window.Name,
                State = state,
                Label = state.ToString(),
                SourceLine = OfficeSourcePrefix + latest.RoleLabelSnapshot,
                AgeText = FormatAge(latest.PostedAtUtc, today, nowUtc),
                Note = latest.Note,
                NotePostedText = string.IsNullOrWhiteSpace(latest.Note) ? null : $"Posted {_clock.ToManila(latest.PostedAtUtc).ToString("h:mm tt", CultureInfo.InvariantCulture)} today",
                CutoffReached = latest.CutoffReached,
                OutsideServiceHours = IsOutsideServiceHours(window, nowUtc, settings),
                ServiceHours = FormatServiceHours(window, settings),
                IsStale = nowUtc - latest.PostedAtUtc > TimeSpan.FromMinutes(60),
                StudentReport = state == DisplayState.Closed
                    ? WithConflict(student, latestReport, latest.PostedAtUtc, StudentReportView.AfterClosedText)
                    : student
            };
        }

        if (latest is not null)
        {
            var hint = ServiceHint(latest, today, nowUtc, settings);
            return Unconfirmed(
                window,
                LastPostPrefix + FormatAge(latest.PostedAtUtc, today, nowUtc),
                hint,
                student,
                nowUtc,
                settings);
        }

        return Unconfirmed(window, NoPostText, hint: null, student, nowUtc, settings);
    }

    private bool IsOutsideServiceHours(ServiceWindow window, DateTime nowUtc, SystemSettings settings)
    {
        var officeHours = window.Office?.Hours ?? settings.DefaultOfficeHours;
        if (!TryParseOfficeHours(officeHours, out var days, out var opensAt, out var closesAt))
        {
            opensAt = settings.ServiceHoursStart;
            closesAt = settings.ServiceHoursEnd;
            days = null;
        }

        var local = _clock.ToManila(nowUtc);
        var time = TimeOnly.FromDateTime(local);
        return (days is not null && !days.Contains(local.DayOfWeek))
            || time < opensAt
            || time >= closesAt;
    }

    private static string FormatServiceHours(ServiceWindow window, SystemSettings settings) =>
        window.Office?.Hours ?? settings.DefaultOfficeHours;

    private static bool TryParseOfficeHours(
        string text, out HashSet<DayOfWeek>? days, out TimeOnly opensAt, out TimeOnly closesAt)
    {
        days = null;
        opensAt = default;
        closesAt = default;

        var parts = text.Split(',', 2, StringSplitOptions.TrimEntries);
        var timeRange = parts.Length == 2 ? parts[1] : parts[0];
        var timeMatch = Regex.Match(timeRange, @"^(\d{1,2}:\d{2}\s+[AP]M)\s*[-–]\s*(\d{1,2}:\d{2}\s+[AP]M)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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

        var dayMatch = Regex.Match(parts[0], @"^(Mon|Tue|Wed|Thu|Fri|Sat|Sun)(?:\s*[-–]\s*(Mon|Tue|Wed|Thu|Fri|Sat|Sun))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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

    // Only promise an update while the office is serving: before opening say when it
    // starts, after closing say nothing (an overnight "waiting" would never resolve).
    private string? ServiceHint(OfficeStatus latest, DateOnly today, DateTime nowUtc, SystemSettings settings)
    {
        var timeOfDay = TimeOnly.FromDateTime(_clock.ToManila(nowUtc));
        if (timeOfDay < settings.ServiceHoursStart)
        {
            return OpensAtPrefix + settings.ServiceHoursStart.ToString("h:mm tt", CultureInfo.InvariantCulture);
        }
        if (timeOfDay >= settings.ServiceHoursEnd)
        {
            return null;
        }
        return latest.ServiceDate == today ? WaitingFreshText : WaitingFirstText;
    }

    private WindowStatusView Unconfirmed(
        ServiceWindow window, string secondaryText, string? hint, StudentReportView student, DateTime nowUtc, SystemSettings settings) => new()
        {
        WindowId = window.Id,
        WindowName = window.Name,
        State = DisplayState.Unconfirmed,
        OutsideServiceHours = IsOutsideServiceHours(window, nowUtc, settings),
        ServiceHours = FormatServiceHours(window, settings),
        Label = UnconfirmedLabel,
        SourceLine = null,
        AgeText = secondaryText,
        Note = null,
        Hint = hint,
        CutoffReached = false,
        StudentReport = student
        };

    private static StudentReportView BuildStudentBlock(
        QueueReport? latest, int reportsToday, DateOnly today, TimeSpan threshold, DateTime nowUtc)
    {
        if (latest is null
            || latest.ServiceDate != today
            || nowUtc - latest.CreatedAtUtc > threshold)
        {
            return new StudentReportView { Message = StudentReportView.NoRecentReportsText };
        }

        return new StudentReportView
        {
            HasRecentReport = true,
            Level = latest.Level,
            LevelText = DescribeLevel(latest.Level),
            AgeText = FormatElapsed(nowUtc - latest.CreatedAtUtc),
            CountText = reportsToday == 1 ? "1 report today" : $"{reportsToday} reports today",
            SourceLabel = StudentReportView.SourceLabelText
        };
    }

    // A student report newer than the official Closed post (or made during a suspension)
    // disagrees with the pill; say so instead of leaving the student to guess which wins.
    private static StudentReportView WithConflict(
        StudentReportView student, QueueReport? report, DateTime officialSinceUtc, string note) =>
        student.HasRecentReport && report!.CreatedAtUtc > officialSinceUtc
            ? new StudentReportView
            {
                HasRecentReport = true,
                Level = student.Level,
                LevelText = student.LevelText,
                AgeText = student.AgeText,
                CountText = student.CountText,
                SourceLabel = student.SourceLabel,
                ConflictNote = note
            }
            : student;

    private string FormatAge(DateTime fromUtc, DateOnly today, DateTime nowUtc)
    {
        var fromDay = DateOnly.FromDateTime(_clock.ToManila(fromUtc));
        var daysAgo = today.DayNumber - fromDay.DayNumber;

        if (daysAgo == 1) return "yesterday";
        if (daysAgo >= 2) return $"{daysAgo} days ago";

        return FormatElapsed(nowUtc - fromUtc);
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.FromMinutes(1)) return "just now";
        if (elapsed < TimeSpan.FromHours(1)) return $"{(int)elapsed.TotalMinutes} min ago";
        return $"{(int)elapsed.TotalHours} h {elapsed.Minutes} min ago";
    }

    private static DisplayState ToDisplayState(WindowState state) => state switch
    {
        WindowState.Open => DisplayState.Open,
        WindowState.Limited => DisplayState.Limited,
        WindowState.Closed => DisplayState.Closed,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
    };

    private static string DescribeLevel(QueueLevel level) => level switch
    {
        QueueLevel.Short => "Short",
        QueueLevel.Moderate => "Moderate",
        QueueLevel.Long => "Long",
        QueueLevel.NotMoving => "Not moving",
        _ => level.ToString()
    };
}