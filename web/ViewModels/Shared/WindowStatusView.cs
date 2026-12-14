using IskoCheck.Web.Models;

namespace IskoCheck.Web.ViewModels.Shared;

public enum DisplayState
{
    Open,
    Limited,
    Closed,
    Unconfirmed,
    Suspended
}

public class SuspensionBannerView
{
    /// <summary>Unique per suspension, so a new suspension shows even if an earlier one was dismissed.</summary>
    public string Key { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public SuspensionType Type { get; init; }
    public SuspensionSource SourceKind { get; init; }
    public string SourceUrl { get; init; } = string.Empty;
    public string AgeText { get; init; } = string.Empty;
}

public class StudentReportView
{
    public const string NoRecentReportsText = "No recent student reports";
    public const string SourceLabelText = "Student-reported";
    public const string AfterClosedText = "Reported after the office posted Closed";
    public const string DuringSuspensionText = "Reported during the official suspension";

    public bool HasRecentReport { get; init; }

    // True during the demo typhoon simulation: the student block is not shown at all.
    public bool Hidden { get; init; }
    public string? Message { get; init; }
    public QueueLevel? Level { get; init; }
    public string? LevelText { get; init; }
    public string? AgeText { get; init; }
    public string? CountText { get; init; }
    public string? SourceLabel { get; init; }

    // Set when the report is newer than an official Closed post or falls inside a suspension.
    public string? ConflictNote { get; init; }
}

public class WindowStatusView
{
    public const string CutoffBadgeText = "Queue cut-off reached";

    public int WindowId { get; init; }
    public string WindowName { get; init; } = string.Empty;
    public DisplayState State { get; init; }
    public string Explanation => ExplanationFor(State);
    public static string ExplanationFor(DisplayState state) => state switch
    {
        DisplayState.Open => "The office says this window is serving now.",
        DisplayState.Limited => "The office says this window is serving with limits. Check the note.",
        DisplayState.Closed => "The office says this window is not serving now.",
        DisplayState.Unconfirmed => "There is no current office update, so today’s status is not confirmed.",
        DisplayState.Suspended => "An official suspension is in effect, so office status is hidden.",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
    public string Label { get; init; } = string.Empty;
    public string? SourceLine { get; init; }
    public string AgeText { get; init; } = string.Empty;
    public string? Note { get; init; }
    public string? NotePostedText { get; init; }

    // Unconfirmed only: what the student is waiting for, so a morning board of grey pills reads as expected.
    public string? Hint { get; init; }
    public bool CutoffReached { get; init; }
    public bool OutsideServiceHours { get; init; }
    public string? ServiceHours { get; init; }
    public bool IsStale { get; init; }
    public SuspensionBannerView? SuspensionBanner { get; init; }
    public StudentReportView StudentReport { get; init; } = new();

    public string? Summary => State is DisplayState.Open or DisplayState.Limited
        && StudentReport.HasRecentReport && StudentReport.Level is QueueLevel.Long or QueueLevel.NotMoving
        ? $"Office says {State.ToString().ToLowerInvariant()} · students report {(StudentReport.Level == QueueLevel.Long ? "a long queue" : "the queue is not moving")} ({StudentReport.AgeText})"
        : null;
}