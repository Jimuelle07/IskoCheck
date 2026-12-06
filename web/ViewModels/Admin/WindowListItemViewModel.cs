using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Admin;

public class WindowListItemViewModel
{
    public int Id { get; set; }
    public int OfficeId { get; set; }
    public string OfficeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string RoleLabel { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public WindowStatusView? BoardStatus { get; set; }
}