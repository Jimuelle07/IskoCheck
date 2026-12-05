using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Board;

public class BoardViewModel
{
    public SuspensionBannerView? Banner { get; init; }
    public List<BoardCardViewModel> Cards { get; init; } = new();
}
