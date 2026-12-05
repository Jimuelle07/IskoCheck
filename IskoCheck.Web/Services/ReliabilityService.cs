using IskoCheck.Web.Models;

namespace IskoCheck.Web.Services;

public static class ReliabilityService
{
    private const int WindowDays = 30;
    private const int MinimumConfirmations = 5;
    private const string NotEnoughText = "Not enough confirmations yet";

    public static DateOnly EarliestIncludedServiceDate(DateOnly today) =>
        today.AddDays(-WindowDays);

    public static string Compute(
        IEnumerable<Confirmation> confirmations,
        int officeId,
        DateOnly today)
    {
        var earliest = EarliestIncludedServiceDate(today);
        var rows = confirmations
            .Where(c => c.ServiceWindow is { IsActive: true } serviceWindow
                        && serviceWindow.OfficeId == officeId
                        && c.ServiceDate >= earliest
                        && c.ServiceDate <= today)
            .ToList();

        if (rows.Count < MinimumConfirmations)
        {
            return NotEnoughText;
        }

        var matched = rows.Count(c => c.Matched);
        var pct = (int)Math.Round(matched * 100.0 / rows.Count, MidpointRounding.AwayFromZero);
        return $"{pct}% matched \u00B7 {rows.Count} confirmations, last 30 days";
    }
}
