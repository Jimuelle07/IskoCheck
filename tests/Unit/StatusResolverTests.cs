using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using Microsoft.Extensions.Time.Testing;
using IskoCheck.Web.ViewModels.Shared;

public class StatusResolverTests
{
    // 13:00 Manila on 2026-11-23. Every scenario below is written in Manila wall time
    // and converted here, so no test depends on the machine clock or the host time zone.
    private static readonly DateTime Now = Manila(2026, 11, 23, 13, 0);

    private static readonly ServiceWindow Window = new() { Id = 1, Name = "Window 1" };

    private static readonly SystemSettings Settings = new()
    {
        Id = 1,
        StalenessThresholdMinutes = 240,
        ServiceHoursStart = new TimeOnly(8, 0),
        ServiceHoursEnd = new TimeOnly(17, 0)
    };

    /// <summary>Manila wall-clock time expressed as the equivalent UTC instant (UTC+8, no DST).</summary>
    private static DateTime Manila(int year, int month, int day, int hour, int minute) =>
        new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-8);

    private static DateOnly ManilaDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(8));

    private static WindowStatusView Resolve(
        OfficeStatus? post = null,
        Suspension? active = null,
        QueueReport? report = null,
        int reportsToday = 0,
        DateTime? now = null,
        string? officeHours = null)
    {
        var at = now ?? Now;
        var clock = new ClockService(new FakeTimeProvider(new DateTimeOffset(at)));
        var resolver = new StatusResolver(clock);

        var window = officeHours is null
            ? Window
            : new ServiceWindow { Id = Window.Id, Name = Window.Name, Office = new Office { Hours = officeHours } };
        return resolver.Resolve(window, post, active, report, reportsToday, at, Settings);
    }

    private static OfficeStatus MakePost(
        DateTime postedAtUtc,
        WindowState state = WindowState.Open,
        string? note = null,
        bool cutoff = false) => new()
        {
            State = state,
            Note = note,
            CutoffReached = cutoff,
            PostedAtUtc = postedAtUtc,
            ServiceDate = ManilaDate(postedAtUtc),
            RoleLabelSnapshot = "Registrar window rep"
        };

    private static Suspension MakeSuspension(
        DateTime startsAtUtc,
        DateTime endsAtUtc,
        DateTime publishedAtUtc,
        int id = 1,
        string title = "Classes suspended") => new()
        {
            Id = id,
            Title = title,
            SourceUrl = "https://example.com/suspension",
            Type = SuspensionType.Classes,
            SourceKind = SuspensionSource.Pup,
            StartsAtUtc = startsAtUtc,
            EndsAtUtc = endsAtUtc,
            PublishedAtUtc = publishedAtUtc
        };

    private static QueueReport MakeReport(DateTime createdAtUtc, QueueLevel level = QueueLevel.Long) => new()
    {
        Level = level,
        CreatedAtUtc = createdAtUtc,
        ServiceDate = ManilaDate(createdAtUtc),
        DeviceHash = new string('a', 64)
    };

    [Test]
    public void Resolve_PostOlderThanThreshold_ReturnsUnconfirmed()
    {
        // Clock 13:00, threshold 240 min, an Open post at 08:00 today: 5 h old.
        var view = Resolve(post: MakePost(Manila(2026, 11, 23, 8, 0), WindowState.Open, "Open until noon", cutoff: true));

        Assert.That(view.State, Is.EqualTo(DisplayState.Unconfirmed));
        Assert.That(view.Label, Is.EqualTo("Unconfirmed today"));
        Assert.That(view.AgeText, Is.EqualTo("Last official post 5 h 0 min ago"));
        Assert.That(view.SourceLine, Is.Null);
        Assert.That(view.Note, Is.Null);
        Assert.That(view.CutoffReached, Is.False);
        Assert.That(view.Label + " " + view.AgeText, Does.Not.Contain("Open"));
    }

    [Test]
    public void Resolve_PreviousDayPost_ReturnsUnconfirmed()
    {
        // Open yesterday at 16:00, read today at 09:00, threshold 240 min.
        var view = Resolve(
            post: MakePost(Manila(2026, 11, 22, 16, 0), WindowState.Open, "Closed at 5 PM"),
            now: Manila(2026, 11, 23, 9, 0));

        Assert.That(view.State, Is.EqualTo(DisplayState.Unconfirmed));
        Assert.That(view.Label, Is.EqualTo("Unconfirmed today"));
        Assert.That(view.AgeText, Is.EqualTo("Last official post yesterday"));
        Assert.That(view.SourceLine, Is.Null);
        Assert.That(view.Note, Is.Null);
    }

    [Test]
    public void Resolve_FreshPost_ShowsStateWithRoleLabel()
    {
        // Open two hours ago today, threshold 240 min, snapshot Registrar window rep.
        var view = Resolve(post: MakePost(Manila(2026, 11, 23, 11, 0), WindowState.Open, "Back at 3 PM", cutoff: true));

        Assert.That(view.State, Is.EqualTo(DisplayState.Open));
        Assert.That(view.Label, Is.EqualTo("Open"));
        Assert.That(view.SourceLine, Is.EqualTo("Official office \u00B7 Registrar window rep"));
        Assert.That(view.AgeText, Is.EqualTo("2 h 0 min ago"));
        Assert.That(view.Note, Is.EqualTo("Back at 3 PM"));
        Assert.That(view.CutoffReached, Is.True);
    }

    [TestCase(7, 59, true)]
    [TestCase(8, 0, false)]
    [TestCase(17, 0, true)]
    public void Resolve_OutsideServiceHours_ReflectsManilaTime(int hour, int minute, bool outside)
    {
        var now = Manila(2026, 11, 24, hour, minute);
        var view = Resolve(
            post: MakePost(now.AddMinutes(-10)),
            now: now);

        Assert.That(view.OutsideServiceHours, Is.EqualTo(outside));
        Assert.That(view.ServiceHours, Is.EqualTo(Settings.DefaultOfficeHours));
    }

    [Test]
    public void Resolve_OfficeHours_ApplyDayAndTimeRanges()
    {
        var outsideAfterClose = Resolve(
            post: MakePost(Manila(2026, 11, 25, 15, 30)),
            now: Manila(2026, 11, 25, 15, 30),
            officeHours: "Wed–Sat, 9:00 AM–3:00 PM");
        var outsideMonday = Resolve(
            post: MakePost(Manila(2026, 11, 23, 10, 0)),
            now: Manila(2026, 11, 23, 10, 0),
            officeHours: "Wed–Sat, 9:00 AM–3:00 PM");
        var inside = Resolve(
            post: MakePost(Manila(2026, 11, 25, 10, 0)),
            now: Manila(2026, 11, 25, 10, 0),
            officeHours: "Wed–Sat, 9:00 AM–3:00 PM");

        Assert.That(outsideAfterClose.OutsideServiceHours, Is.True);
        Assert.That(outsideMonday.OutsideServiceHours, Is.True);
        Assert.That(inside.OutsideServiceHours, Is.False);
        Assert.That(inside.ServiceHours, Is.EqualTo("Wed–Sat, 9:00 AM–3:00 PM"));
    }

    [Test]
    public void Resolve_UnparseableOfficeHours_FallsBackToSettings()
    {
        var inside = Resolve(
            post: MakePost(Manila(2026, 11, 25, 16, 0)),
            now: Manila(2026, 11, 25, 16, 0),
            officeHours: "Hours unavailable");

        Assert.That(inside.OutsideServiceHours, Is.False);
        Assert.That(inside.ServiceHours, Is.EqualTo("Hours unavailable"));
    }

    [Test]
    public void Resolve_PostOlderThanOneHour_WithinThreshold_ShowsStaleFlag()
    {
        var stale = Resolve(post: MakePost(Now.AddMinutes(-61)));
        var current = Resolve(post: MakePost(Now.AddMinutes(-60)));

        Assert.That(stale.IsStale, Is.True);
        Assert.That(current.IsStale, Is.False);
        Assert.That(stale.State, Is.EqualTo(DisplayState.Open));
    }

    [Test]
    public void Resolve_ActiveSuspension_NeverOpenOrLimited()
    {
        // An active Classes suspension plus a fresh Open post.
        var view = Resolve(
            post: MakePost(Now.AddMinutes(-5), WindowState.Open, "Open now", cutoff: true),
            active: MakeSuspension(Now.AddHours(-1), Now.AddHours(6), Now.AddHours(-2)));

        Assert.That(view.State, Is.EqualTo(DisplayState.Suspended));
        Assert.That(view.Label, Is.EqualTo("Suspended (official)"));
        Assert.That(view.SourceLine, Is.EqualTo("Official suspension"));
        Assert.That(view.AgeText, Is.EqualTo("2 h 0 min ago"));
        Assert.That(view.Note, Is.Null);
        Assert.That(view.CutoffReached, Is.False);
        Assert.That(view.SuspensionBanner!.SourceUrl, Is.EqualTo("https://example.com/suspension"));
        Assert.That(view.SuspensionBanner.AgeText, Is.EqualTo("2 h 0 min ago"));
        Assert.That(new[] { DisplayState.Open, DisplayState.Limited }, Does.Not.Contain(view.State));
    }

    [Test]
    public void Resolve_PostAtThreshold_IsStillOfficialAndOneMinuteOlderIsNot()
    {
        var atThreshold = Resolve(post: MakePost(Now.AddMinutes(-240)));
        var oneMinuteOlder = Resolve(post: MakePost(Now.AddMinutes(-241)));

        Assert.That(atThreshold.State, Is.EqualTo(DisplayState.Open));
        Assert.That(atThreshold.Label, Is.EqualTo("Open"));
        Assert.That(atThreshold.AgeText, Is.EqualTo("4 h 0 min ago"));

        Assert.That(oneMinuteOlder.State, Is.EqualTo(DisplayState.Unconfirmed));
        Assert.That(oneMinuteOlder.Label, Is.EqualTo("Unconfirmed today"));
        Assert.That(oneMinuteOlder.AgeText, Is.EqualTo("Last official post 4 h 1 min ago"));
    }

    [Test]
    public void Resolve_NoPost_ReturnsUnconfirmedWithNoPostText()
    {
        var view = Resolve();

        Assert.That(view.State, Is.EqualTo(DisplayState.Unconfirmed));
        Assert.That(view.Label, Is.EqualTo("Unconfirmed today"));
        Assert.That(view.AgeText, Is.EqualTo("No official post yet"));
        Assert.That(view.SourceLine, Is.Null);
    }

    [TestCase(SuspensionType.Classes)]
    [TestCase(SuspensionType.Work)]
    [TestCase(SuspensionType.ClassesAndWork)]
    public void Resolve_ActiveSuspension_OverridesForEveryType(SuspensionType type)
    {
        var suspension = MakeSuspension(Now.AddHours(-1), Now.AddHours(6), Now.AddHours(-2));
        suspension.Type = type;

        var view = Resolve(post: MakePost(Now.AddMinutes(-5)), active: suspension);

        Assert.That(view.State, Is.EqualTo(DisplayState.Suspended));
    }

    [Test]
    public void Resolve_Suspension_IsActiveAtItsStartButNotAtItsEnd()
    {
        var atStart = Resolve(active: MakeSuspension(Now, Now.AddHours(8), Now.AddHours(-1)));
        var atEnd = Resolve(active: MakeSuspension(Now.AddHours(-8), Now, Now.AddHours(-9)));

        Assert.That(atStart.State, Is.EqualTo(DisplayState.Suspended));
        Assert.That(atEnd.State, Is.EqualTo(DisplayState.Unconfirmed));
    }

    [Test]
    public void FindActive_LatestPublishedWinsAndInactiveOnesAreIgnored()
    {
        var older = MakeSuspension(Now.AddHours(-3), Now.AddHours(5), Now.AddHours(-3), id: 1, title: "Older");
        var newer = MakeSuspension(Now.AddHours(-2), Now.AddHours(5), Now.AddHours(-1), id: 2, title: "Newer");
        var expired = MakeSuspension(Now.AddHours(-9), Now.AddHours(-1), Now, id: 3, title: "Expired");

        var found = StatusResolver.FindActive(new[] { older, newer, expired }, Now);

        Assert.That(found!.Title, Is.EqualTo("Newer"));
    }

    [Test]
    public void Resolve_FreshPostWithoutCutoff_ReportsNoCutoff()
    {
        var view = Resolve(post: MakePost(Now.AddMinutes(-30)));

        Assert.That(view.CutoffReached, Is.False);
    }

    [TestCase(WindowState.Open)]
    [TestCase(WindowState.Limited)]
    [TestCase(WindowState.Closed)]
    public void Resolve_StalePost_NeverShowsTheOldStateWord(WindowState state)
    {
        var view = Resolve(post: MakePost(Now.AddMinutes(-300), state, "Old note"));

        var text = string.Join(" ", view.Label, view.SourceLine, view.AgeText, view.Note);
        Assert.That(text, Does.Not.Contain(state.ToString()));
    }

    [Test]
    public void Resolve_PreviousDayPost_ReturnsUnconfirmedEvenIfMinutesOld()
    {
        // 23:59 yesterday, read at 00:02 today: three minutes old, still not today's news.
        var view = Resolve(
            post: MakePost(Manila(2026, 11, 23, 23, 59)),
            now: Manila(2026, 11, 24, 0, 2));

        Assert.That(view.State, Is.EqualTo(DisplayState.Unconfirmed));
        Assert.That(view.AgeText, Is.EqualTo("Last official post yesterday"));
    }

    [TestCase(1, "Last official post yesterday")]
    [TestCase(2, "Last official post 2 days ago")]
    [TestCase(5, "Last official post 5 days ago")]
    public void Resolve_PostFromAnEarlierServiceDay_UsesADayBasedAge(int daysAgo, string expected)
    {
        var view = Resolve(post: MakePost(Now.AddDays(-daysAgo), WindowState.Closed));

        Assert.That(view.State, Is.EqualTo(DisplayState.Unconfirmed));
        Assert.That(view.AgeText, Is.EqualTo(expected));
    }

    [TestCase(0, "just now")]
    [TestCase(30, "just now")]
    [TestCase(59, "just now")]
    [TestCase(60, "1 min ago")]
    [TestCase(3540, "59 min ago")]
    [TestCase(3600, "1 h 0 min ago")]
    [TestCase(3900, "1 h 5 min ago")]
    [TestCase(7500, "2 h 5 min ago")]
    public void Resolve_AgeTextOnTheSameDay_FollowsTheFormat(int secondsAgo, string expected)
    {
        var view = Resolve(post: MakePost(Now.AddSeconds(-secondsAgo)));

        Assert.That(view.AgeText, Is.EqualTo(expected));
    }

    [Test]
    public void Resolve_NoStudentReport_SaysNoRecentReports()
    {
        var view = Resolve(post: MakePost(Now.AddMinutes(-5)));

        Assert.That(view.StudentReport.HasRecentReport, Is.False);
        Assert.That(view.StudentReport.Message, Is.EqualTo("No recent student reports"));
    }

    [Test]
    public void Resolve_StudentReportOlderThanThreshold_SaysNoRecentReports()
    {
        var view = Resolve(report: MakeReport(Now.AddMinutes(-241)), reportsToday: 3);

        Assert.That(view.StudentReport.HasRecentReport, Is.False);
        Assert.That(view.StudentReport.Message, Is.EqualTo("No recent student reports"));
    }

    [Test]
    public void Resolve_StudentReportFromThePreviousServiceDay_SaysNoRecentReports()
    {
        var view = Resolve(
            report: MakeReport(Manila(2026, 11, 23, 23, 59)),
            reportsToday: 1,
            now: Manila(2026, 11, 24, 0, 2));

        Assert.That(view.StudentReport.HasRecentReport, Is.False);
        Assert.That(view.StudentReport.Message, Is.EqualTo("No recent student reports"));
    }

    [Test]
    public void Resolve_StudentReport_SeparateFromOfficialState()
    {
        var view = Resolve(
            post: MakePost(Now.AddMinutes(-10), WindowState.Closed),
            report: MakeReport(Now.AddMinutes(-3), QueueLevel.Short),
            reportsToday: 1);

        // Official block: the rep's Closed, untouched by the student report.
        Assert.That(view.State, Is.EqualTo(DisplayState.Closed));
        Assert.That(view.Label, Is.EqualTo("Closed"));
        Assert.That(view.SourceLine, Is.EqualTo("Official office \u00B7 Registrar window rep"));
        Assert.That(view.AgeText, Is.EqualTo("10 min ago"));

        // Separate student block with its own source, level, age and count.
        Assert.That(view.StudentReport.HasRecentReport, Is.True);
        Assert.That(view.StudentReport.SourceLabel, Is.EqualTo("Student-reported"));
        Assert.That(view.StudentReport.LevelText, Is.EqualTo("Short"));
        Assert.That(view.StudentReport.AgeText, Is.EqualTo("3 min ago"));
        Assert.That(view.StudentReport.CountText, Is.EqualTo("1 report today"));
    }

    [TestCase(1, "1 report today")]
    [TestCase(2, "2 reports today")]
    [TestCase(5, "5 reports today")]
    public void Resolve_ReportCount_SingularForOne_PluralOtherwise(int reportsToday, string expected)
    {
        var view = Resolve(report: MakeReport(Now.AddMinutes(-3)), reportsToday: reportsToday);

        Assert.That(view.StudentReport.CountText, Is.EqualTo(expected));
    }

    [Test]
    public void Resolve_PreviousDayPost_HintsFirstUpdate()
    {
        var view = Resolve(post: MakePost(Now.AddDays(-1)));

        Assert.That(view.Hint, Is.EqualTo("Waiting for the office\u2019s first update today"));
        Assert.That(view.AgeText, Is.EqualTo("Last official post yesterday"));
    }

    [Test]
    public void Resolve_StaleSameDayPost_HintsFreshUpdate()
    {
        var view = Resolve(post: MakePost(Now.AddMinutes(-241)));

        Assert.That(view.Hint, Is.EqualTo("Waiting for a fresh update from the office"));
    }

    [Test]
    public void Resolve_NoPost_OrFreshPost_HasNoHint()
    {
        Assert.That(Resolve().Hint, Is.Null);
        Assert.That(Resolve(post: MakePost(Now.AddMinutes(-10), WindowState.Open)).Hint, Is.Null);
    }

    [TestCase(7, 30, "Office updates usually start at 8:00 AM")]
    [TestCase(9, 0, "Waiting for the office\u2019s first update today")]
    [TestCase(16, 59, "Waiting for the office\u2019s first update today")]
    [TestCase(17, 0, null)]
    [TestCase(21, 0, null)]
    public void Resolve_PreviousDayPost_HintFollowsServiceHours(int hour, int minute, string? expected)
    {
        var now = Manila(2026, 11, 23, hour, minute);

        var view = Resolve(post: MakePost(now.AddDays(-1)), now: now);

        Assert.That(view.State, Is.EqualTo(DisplayState.Unconfirmed));
        Assert.That(view.Hint, Is.EqualTo(expected));
    }

    [Test]
    public void Resolve_ReportAfterClosedPost_FlagsConflict()
    {
        var view = Resolve(
            post: MakePost(Now.AddMinutes(-10), WindowState.Closed),
            report: MakeReport(Now.AddMinutes(-3), QueueLevel.Short),
            reportsToday: 1);

        Assert.That(view.StudentReport.ConflictNote, Is.EqualTo("Reported after the office posted Closed"));
        Assert.That(view.State, Is.EqualTo(DisplayState.Closed));
    }

    [Test]
    public void Resolve_ReportBeforeClosedPost_OrOpenPost_NoConflict()
    {
        var beforeClosed = Resolve(
            post: MakePost(Now.AddMinutes(-10), WindowState.Closed),
            report: MakeReport(Now.AddMinutes(-20), QueueLevel.Short),
            reportsToday: 1);
        var afterOpen = Resolve(
            post: MakePost(Now.AddMinutes(-10), WindowState.Open),
            report: MakeReport(Now.AddMinutes(-3), QueueLevel.Short),
            reportsToday: 1);

        Assert.That(beforeClosed.StudentReport.HasRecentReport, Is.True);
        Assert.That(beforeClosed.StudentReport.ConflictNote, Is.Null);
        Assert.That(afterOpen.StudentReport.HasRecentReport, Is.True);
        Assert.That(afterOpen.StudentReport.ConflictNote, Is.Null);
    }

    [Test]
    public void Resolve_ReportDuringSuspension_FlagsConflict()
    {
        var suspension = MakeSuspension(Now.AddMinutes(-10), Now.AddHours(1), Now.AddMinutes(-30));
        var during = Resolve(
            active: suspension,
            report: MakeReport(Now.AddMinutes(-3), QueueLevel.Short),
            reportsToday: 1);
        var before = Resolve(
            active: suspension,
            report: MakeReport(Now.AddMinutes(-20), QueueLevel.Short),
            reportsToday: 1);

        Assert.That(during.State, Is.EqualTo(DisplayState.Suspended));
        Assert.That(during.StudentReport.ConflictNote, Is.EqualTo("Reported during the official suspension"));
        Assert.That(before.StudentReport.HasRecentReport, Is.True);
        Assert.That(before.StudentReport.ConflictNote, Is.Null);
    }

    [TestCase(typeof(WindowStatusView))]
    [TestCase(typeof(SuspensionBannerView))]
    [TestCase(typeof(StudentReportView))]
    public void ViewModels_CarryNoUserOrPaymentFields(Type type)
    {
        var forbidden = new[] { "User", "Email", "Fee", "Amount", "Receipt", "Payment", "Credential" };
        var names = type.GetProperties().Select(p => p.Name);

        Assert.That(names.Any(n => forbidden.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase))), Is.False);
    }
}
