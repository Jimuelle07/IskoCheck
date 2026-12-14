using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Window;

public class WindowDetailsViewModel
{
    public int WindowId { get; init; }
    public int OfficeId { get; init; }
    public string WindowName { get; init; } = string.Empty;
    public string OfficeName { get; init; } = string.Empty;
    public string? WindowDescription { get; init; }
    public WindowStatusView Status { get; init; } = new();
    public QueueLevel? QueueLevel { get; set; }
    public bool? Matched { get; set; }
    public string? Decision { get; set; }
}
