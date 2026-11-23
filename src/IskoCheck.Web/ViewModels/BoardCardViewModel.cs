using IskoCheck.Web.Models;

namespace IskoCheck.Web.ViewModels;

// Public board card. Holds no user id, name or email by design.
public class BoardCardViewModel
{
    public int WindowId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    public string WindowName { get; set; } = string.Empty;
    public BoardLatestPostViewModel? LatestPost { get; set; }
}

public class BoardLatestPostViewModel
{
    public WindowState State { get; set; }
    public string? Note { get; set; }
    public bool CutoffReached { get; set; }
    public string RoleLabelSnapshot { get; set; } = string.Empty;
}
