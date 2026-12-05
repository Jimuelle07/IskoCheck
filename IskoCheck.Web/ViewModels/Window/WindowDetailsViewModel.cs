using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Window;

public class WindowDetailsViewModel
{
    public int WindowId { get; init; }
    public string WindowName { get; init; } = string.Empty;
    public string OfficeName { get; init; } = string.Empty;
    public string? WindowDescription { get; init; }
    public WindowStatusView Status { get; init; } = new();
    public string ReliabilityText { get; init; } = string.Empty;
    public QueueLevel? QueueLevel { get; set; }
    public bool? Matched { get; set; }
    public string? Decision { get; set; }
}
