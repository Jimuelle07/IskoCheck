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

    public bool HasRecentReport { get; init; }
    public string? Message { get; init; }
    public string? LevelText { get; init; }
    public string? AgeText { get; init; }
    public string? CountText { get; init; }
    public string? SourceLabel { get; init; }
}

public class WindowStatusView
{
    public const string CutoffBadgeText = "Queue cut-off reached";

    public int WindowId { get; init; }
    public string WindowName { get; init; } = string.Empty;
    public DisplayState State { get; init; }
    public string Label { get; init; } = string.Empty;
    public string? SourceLine { get; init; }
    public string AgeText { get; init; } = string.Empty;
    public string? Note { get; init; }
    public bool CutoffReached { get; init; }
    public SuspensionBannerView? SuspensionBanner { get; init; }
    public StudentReportView StudentReport { get; init; } = new();
}