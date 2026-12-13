using IskoCheck.Web.Services;

namespace IskoCheck.Web.ViewModels.Admin;

public sealed record MetricsViewModel(
    WeeklyMetrics Metrics,
    IReadOnlyDictionary<int, string> OfficeNames);