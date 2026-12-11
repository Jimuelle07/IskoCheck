using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Board;

public class BoardViewModel
{
    public SuspensionBannerView? Banner { get; init; }
    public IReadOnlyList<OfficeGroupViewModel> OfficeGroups { get; init; } = [];
}
