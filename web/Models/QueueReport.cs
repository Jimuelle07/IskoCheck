namespace IskoCheck.Web.Models;

public class QueueReport
{
    public int Id { get; set; }
    public int ServiceWindowId { get; set; }
    public QueueLevel Level { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateOnly ServiceDate { get; set; }

    // 64-char hex SHA-256 of the ic_did cookie plus salt; never the raw cookie or an IP (D8).
    public string DeviceHash { get; set; } = string.Empty;

    public string? StudentHash { get; set; }

    public ServiceWindow? ServiceWindow { get; set; }
}
