namespace IskoCheck.Web.ViewModels;

public class BoardViewModel
{
    public SuspensionBannerView? Banner { get; init; }
    public List<BoardCardViewModel> Cards { get; init; } = new();
}
