using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using Microsoft.Extensions.Time.Testing;

public class StatusResolverTests
{
    private static readonly DateTime Now = new(2026, 11, 23, 6, 0, 0, DateTimeKind.Utc);

    private static readonly ServiceWindow Window = new() { Id = 1, Name = "Window 1" };

    private static readonly SystemSettings Settings = new()
    {
        Id = 1,
        StalenessThresholdMinutes = 240,
        ServiceHoursStart = new TimeOnly(8, 0),
        ServiceHoursEnd = new TimeOnly(17, 0)
    };

    private static DateOnly ManilaDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(8));

    private static WindowStatusView Resolve(
        OfficeStatus? post = null,
        Suspension? active = null,
        QueueReport? report = null,
        int reportsToday = 0,
        DateTime? now = null)
    {
        var at = now ?? Now;
        var clock = new ClockService(new FakeTimeProvider(new DateTimeOffset(at)));
        var resolver = new StatusResolver(clock);

        return resolver.Resolve(Window, post, active, report, reportsToday, at, Settings);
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

[Fact]
public void Resolve_ActiveSuspension_NeverOpenOrLimited()
{
    var view = Resolve(
        post: MakePost(Now.AddMinutes(-5), WindowState.Open, "Open now", cutoff: true),
        active: MakeSuspension(Now.AddHours(-1), Now.AddHours(10), Now.AddHours(-2)));

    Assert.Equal(DisplayState.Suspended, view.State);
    Assert.Equal("Suspended (official)", view.Label);
    Assert.Equal("Official suspension", view.SourceLine);
    Assert.Equal("2 h 0 min ago", view.AgeText);
    Assert.Null(view.Note);
    Assert.False(view.CutoffReached);
    Assert.Equal("https://example.com/suspension", view.SuspensionBanner!.SourceUrl);
    Assert.Equal("2 h 0 min ago", view.SuspensionBanner.AgeText);
}

[Theory]
[InlineData(SuspensionType.Classes)]
[InlineData(SuspensionType.Work)]
[InlineData(SuspensionType.ClassesAndWork)]
public void Resolve_ActiveSuspension_OverridesForEveryType(SuspensionType type)
{
    var suspension = MakeSuspension(Now.AddHours(-1), Now.AddHours(10), Now.AddHours(-2));
    suspension.Type = type;

    var view = Resolve(post: MakePost(Now.AddMinutes(-5)), active: suspension);

    Assert.Equal(DisplayState.Suspended, view.State);
}

[Fact]
public void Resolve_Suspension_IsActiveAtItsStartButNotAtItsEnd()
{
    var atStart = Resolve(active: MakeSuspension(Now, Now.AddHours(8), Now.AddHours(-1)));
    var atEnd = Resolve(active: MakeSuspension(Now.AddHours(-8), Now, Now.AddHours(-9)));

    Assert.Equal(DisplayState.Suspended, atStart.State);
    Assert.Equal(DisplayState.Unconfirmed, atEnd.State);
}

[Fact]
public void FindActive_LatestPublishedWinsAndInactiveOnesAreIgnored()
{
    var older = MakeSuspension(Now.AddHours(-3), Now.AddHours(5), Now.AddHours(-3), id: 1, title: "Older");
    var newer = MakeSuspension(Now.AddHours(-2), Now.AddHours(5), Now.AddHours(-1), id: 2, title: "Newer");
    var expired = MakeSuspension(Now.AddHours(-9), Now.AddHours(-1), Now, id: 3, title: "Expired");

    var found = StatusResolver.FindActive(new[] { older, newer, expired }, Now);

    Assert.Equal("Newer", found!.Title);
}

[Fact]
public void Resolve_FreshPost_ShowsStateWithRoleLabel()
{
    var view = Resolve(post: MakePost(Now.AddMinutes(-30), WindowState.Limited, "Back at 3 PM", cutoff: true));

    Assert.Equal(DisplayState.Limited, view.State);
    Assert.Equal("Limited", view.Label);
    Assert.Equal("Official office \u00B7 Registrar window rep", view.SourceLine);
    Assert.Equal("30 min ago", view.AgeText);
    Assert.Equal("Back at 3 PM", view.Note);
    Assert.True(view.CutoffReached);
}

[Fact]
public void Resolve_FreshPostWithoutCutoff_ReportsNoCutoff()
{
    var view = Resolve(post: MakePost(Now.AddMinutes(-30)));

    Assert.False(view.CutoffReached);
}

[Fact]
public void Resolve_PostExactlyAtThreshold_IsStillFresh()
{
    var view = Resolve(post: MakePost(Now.AddMinutes(-240)));

    Assert.Equal(DisplayState.Open, view.State);
}

[Fact]
public void Resolve_PostOlderThanThreshold_ReturnsUnconfirmed()
{
    var view = Resolve(post: MakePost(Now.AddMinutes(-241), WindowState.Closed, "Old note", cutoff: true));

    Assert.Equal(DisplayState.Unconfirmed, view.State);
    Assert.Equal("Unconfirmed today", view.Label);
    Assert.Equal("Last official post 4 h 1 min ago", view.AgeText);
    Assert.Null(view.Note);
    Assert.False(view.CutoffReached);
}

[Theory]
[InlineData(WindowState.Open)]
[InlineData(WindowState.Limited)]
[InlineData(WindowState.Closed)]
public void Resolve_StalePost_NeverShowsTheOldStateWord(WindowState state)
{
    var view = Resolve(post: MakePost(Now.AddMinutes(-300), state, "Old note"));

    var text = string.Join(" ", view.Label, view.SourceLine, view.AgeText, view.Note);
    Assert.DoesNotContain(state.ToString(), text);
}

[Fact]
public void Resolve_PreviousDayPost_ReturnsUnconfirmedEvenIfMinutesOld()
{
    var now = new DateTime(2026, 11, 23, 16, 2, 0, DateTimeKind.Utc);
    var post = MakePost(new DateTime(2026, 11, 23, 15, 59, 0, DateTimeKind.Utc));

    var view = Resolve(post: post, now: now);

    Assert.Equal(DisplayState.Unconfirmed, view.State);
    Assert.Equal("Last official post yesterday", view.AgeText);
}

[Theory]
[InlineData(1, "Last official post yesterday")]
[InlineData(2, "Last official post 2 days ago")]
[InlineData(5, "Last official post 5 days ago")]
public void Resolve_PostFromAnEarlierServiceDay_UsesADayBasedAge(int daysAgo, string expected)
{
    var view = Resolve(post: MakePost(Now.AddDays(-daysAgo), WindowState.Closed));

    Assert.Equal(DisplayState.Unconfirmed, view.State);
    Assert.Equal(expected, view.AgeText);
}

[Fact]
public void Resolve_NoPost_ReturnsUnconfirmedWithNoPostText()
{
    var view = Resolve();

    Assert.Equal(DisplayState.Unconfirmed, view.State);
    Assert.Equal("Unconfirmed today", view.Label);
    Assert.Equal("No official post yet", view.AgeText);
}

[Theory]
[InlineData(30, "just now")]
[InlineData(59, "just now")]
[InlineData(60, "1 min ago")]
[InlineData(3540, "59 min ago")]
[InlineData(3600, "1 h 0 min ago")]
[InlineData(3900, "1 h 5 min ago")]
[InlineData(7500, "2 h 5 min ago")]
public void Resolve_AgeTextOnTheSameDay_FollowsTheFormat(int secondsAgo, string expected)
{
    var view = Resolve(post: MakePost(Now.AddSeconds(-secondsAgo)));

    Assert.Equal(expected, view.AgeText);
}

[Fact]
public void Resolve_NoStudentReport_SaysNoRecentReports()
{
    var view = Resolve(post: MakePost(Now.AddMinutes(-5)));

    Assert.False(view.StudentReport.HasRecentReport);
    Assert.Equal("No recent student reports", view.StudentReport.Message);
}

[Fact]
public void Resolve_StudentReportOlderThanThreshold_SaysNoRecentReports()
{
    var view = Resolve(report: MakeReport(Now.AddMinutes(-241)), reportsToday: 3);

    Assert.False(view.StudentReport.HasRecentReport);
    Assert.Equal("No recent student reports", view.StudentReport.Message);
}

[Fact]
public void Resolve_StudentReportFromThePreviousServiceDay_SaysNoRecentReports()
{
    var now = new DateTime(2026, 11, 23, 16, 2, 0, DateTimeKind.Utc);
    var report = MakeReport(new DateTime(2026, 11, 23, 15, 59, 0, DateTimeKind.Utc));

    var view = Resolve(report: report, reportsToday: 1, now: now);

    Assert.False(view.StudentReport.HasRecentReport);
}

[Fact]
public void Resolve_StudentReport_SeparateFromOfficialState()
{
    var view = Resolve(
        post: MakePost(Now.AddMinutes(-10), WindowState.Open),
        report: MakeReport(Now.AddMinutes(-3), QueueLevel.NotMoving),
        reportsToday: 4);

    Assert.Equal(DisplayState.Open, view.State);
    Assert.True(view.StudentReport.HasRecentReport);
    Assert.Equal("Not moving", view.StudentReport.LevelText);
    Assert.Equal("3 min ago", view.StudentReport.AgeText);
    Assert.Equal("4 reports today", view.StudentReport.CountText);
    Assert.Equal("Student-reported", view.StudentReport.SourceLabel);
}

[Theory]
[InlineData(typeof(WindowStatusView))]
[InlineData(typeof(SuspensionBannerView))]
[InlineData(typeof(StudentReportView))]
public void ViewModels_CarryNoUserOrPaymentFields(Type type)
{
    var forbidden = new[] { "User", "Email", "Fee", "Amount", "Receipt", "Payment", "Credential" };
    var names = type.GetProperties().Select(p => p.Name);

    Assert.DoesNotContain(names, n => forbidden.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase)));
}
}