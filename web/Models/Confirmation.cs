namespace IskoCheck.Web.Models;

public class Confirmation
{
    public int Id { get; set; }
    public int ServiceWindowId { get; set; }
    public DateOnly ServiceDate { get; set; }
    public bool Matched { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    // 64-char hex SHA-256 of the ic_did cookie plus salt; never the raw cookie or an IP (D8).
    public string DeviceHash { get; set; } = string.Empty;

    public ServiceWindow? ServiceWindow { get; set; }
}
