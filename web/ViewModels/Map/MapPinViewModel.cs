namespace IskoCheck.Web.ViewModels.Map;

/// <summary>One pin per active office in <c>GET /Map/Pins</c> (F-007). Serialised camel-case.</summary>
public class MapPinViewModel
{
    public int OfficeId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Building { get; init; }

    /// <summary>Office hours text, and the days it serves as space-separated DayOfWeek numbers (null if unparseable).</summary>
    public string Hours { get; init; } = string.Empty;
    public string? OpenDays { get; init; }

    public decimal Lat { get; init; }
    public decimal Lng { get; init; }

    /// <summary>Open, Limited, Closed, Unconfirmed or Suspended.</summary>
    public string WorstState { get; init; } = string.Empty;

    public IReadOnlyList<MapWindowViewModel> Windows { get; init; } = [];
    public MapSuspensionViewModel? Suspension { get; init; }
}

/// <summary>One window inside a pin, carrying the same resolved status as its board card.</summary>
public class MapWindowViewModel
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string DisplayState { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? Source { get; init; }
    public string Age { get; init; } = string.Empty;
    public bool Cutoff { get; init; }
    public string? Note { get; init; }

    /// <summary>"Long · 3 min ago · 4 reports today", or the no-recent-reports text.</summary>
    public string? StudentReport { get; init; }
}

/// <summary>The active official suspension shown on every pin while it applies.</summary>
public class MapSuspensionViewModel
{
    public string Key { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string SourceUrl { get; init; } = string.Empty;
    public string Age { get; init; } = string.Empty;
}
