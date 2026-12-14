using System.Text.RegularExpressions;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels.Shared;

namespace IskoCheck.Web.ViewModels.Board;

public partial class OfficeGroupViewModel
{
    public int Id { get; init; }
    public string? Building { get; init; }
    public OfficeKind Kind { get; init; }
    public bool HasMapPin { get; init; }
    public string Name { get; }
    public string Slug { get; }
    public IReadOnlyList<BoardCardViewModel> Windows { get; }
    public IReadOnlyList<OfficeStateCount> StateCounts { get; }

    public OfficeGroupViewModel(string name, IReadOnlyList<BoardCardViewModel> windows)
    {
        Name = name;
        Slug = SlugFor(name);
        Windows = windows;
        var counts = windows.CountBy(card => card.Status.State).ToDictionary();
        StateCounts = Enum.GetValues<DisplayState>()
            .Where(state => counts.ContainsKey(state))
            .Select(state => new OfficeStateCount(state, counts[state]))
            .ToList();
    }

    public static string SlugFor(string name) => SlugSeparators().Replace(name.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex SlugSeparators();
}

public record OfficeStateCount(DisplayState State, int Count)
{
    public string CssName => State.ToString().ToLowerInvariant();
    public string Label => State == DisplayState.Unconfirmed ? "unconfirmed today" : CssName;
}
