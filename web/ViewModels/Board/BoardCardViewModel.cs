using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Board;

public class BoardCardViewModel
{
    public int WindowId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    public string WindowName { get; set; } = string.Empty;

    public string? CardTitleNumber
    {
        get
        {
            var separatorAt = FindTitleSeparator(WindowName);
            return separatorAt < 0 ? null : WindowName[..separatorAt];
        }
    }

    public string CardTitleName
    {
        get
        {
            var separatorAt = FindTitleSeparator(WindowName);
            return separatorAt < 0 ? WindowName : WindowName[(separatorAt + TitleSeparatorLength)..];
        }
    }
    public string? WindowDescription { get; set; }
    public string? OfficeHours { get; set; }
    public string? OfficeContact { get; set; }
    public WindowStatusView Status { get; set; } = new();

    private const int TitleSeparatorLength = 3;

    private static int FindTitleSeparator(string title)
    {
        var enDashAt = title.IndexOf(" – ", StringComparison.Ordinal);
        var hyphenAt = title.IndexOf(" - ", StringComparison.Ordinal);
        if (enDashAt < 0)
            return hyphenAt;
        if (hyphenAt < 0)
            return enDashAt;
        return Math.Min(enDashAt, hyphenAt);
    }
}