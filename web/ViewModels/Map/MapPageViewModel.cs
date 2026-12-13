namespace IskoCheck.Web.ViewModels.Map;

public class MapPageViewModel
{
    public int? OfficeId { get; init; }
    public IReadOnlyList<MapOfficeOptionViewModel> Offices { get; init; } = [];
}

public class MapOfficeOptionViewModel
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Building { get; init; }
    public bool HasMapPin { get; init; }
}
