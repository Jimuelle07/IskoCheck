using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels.Rep;

namespace IskoCheck.Web.ViewModels.Admin;

public class OfficeStatusViewModel
{
    public Office Office { get; init; } = null!;
    public IReadOnlyList<ResolvedWindow> Windows { get; init; } = [];
    public IReadOnlyDictionary<int, PostStatusInputModel> TodayForms { get; init; } = new Dictionary<int, PostStatusInputModel>();
}
