using IskoCheck.Web.Models;
using IskoCheck.Web.Services;

namespace IskoCheck.Web.ViewModels.Admin;

public class OfficeStatusViewModel
{
    public Office Office { get; init; } = null!;
    public IReadOnlyList<ResolvedWindow> Windows { get; init; } = [];
}
