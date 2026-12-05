namespace IskoCheck.Web.ViewModels;

public class BoardCardViewModel
{
    public int WindowId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    public string WindowName { get; set; } = string.Empty;
    public string? WindowDescription { get; set; }
    public WindowStatusView Status { get; set; } = new();
}