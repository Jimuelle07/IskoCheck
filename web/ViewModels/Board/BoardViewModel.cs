using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Board;

public class BoardViewModel
{
    public SuspensionBannerView? Banner { get; init; }
    public List<BoardCardViewModel> Cards { get; init; } = new();

    public IReadOnlyList<OfficeGroupViewModel> OfficeGroups =>
        _officeGroups ??= Cards.GroupBy(card => card.OfficeName)
            .Select(office => new OfficeGroupViewModel(office.Key, office.ToList()))
            .ToList();

    private IReadOnlyList<OfficeGroupViewModel>? _officeGroups;
}
