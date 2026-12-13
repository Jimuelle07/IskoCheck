namespace IskoCheck.Web.ViewModels.Rep;

public class RepWindowCardViewModel
{
    public int WindowId { get; set; }
    public string WindowName { get; set; } = string.Empty;
    public string OfficeName { get; set; } = string.Empty;
    public PostStatusInputModel PostForm { get; set; } = new();
}