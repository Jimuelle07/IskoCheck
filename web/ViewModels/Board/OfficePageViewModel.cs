using IskoCheck.Web.Models;

namespace IskoCheck.Web.ViewModels.Board;

public class OfficePageViewModel
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public OfficeKind Kind { get; init; }
    public string? Building { get; init; }
    public string? Hours { get; init; }
    public string? ContactNumber { get; init; }

    // Set only when the office's pin lies inside CampusBounds.
    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }
    public IReadOnlyList<BoardCardViewModel> Windows { get; init; } = [];
}
