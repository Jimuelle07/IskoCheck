namespace IskoCheck.Web.Models;

public class UsageEvent
{
    public int Id { get; set; }
    public UsageEventType Type { get; set; }

    // Null for board and map views, which are not tied to one window.
    public int? ServiceWindowId { get; set; }

    // Only DecisionReported rows use it: Went, DidNotGo or WentLater.
    public string? Value { get; set; }

    // 64-character hex SHA-256 of the salted ic_did cookie; never store the raw cookie or an IP.
    public string DeviceHash { get; set; } = string.Empty;

    public DateOnly ServiceDate { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public ServiceWindow? ServiceWindow { get; set; }
}
