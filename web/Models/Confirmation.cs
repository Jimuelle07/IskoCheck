namespace IskoCheck.Web.Models;

public class Confirmation
{
    public int Id { get; set; }
    public int ServiceWindowId { get; set; }
    public DateOnly ServiceDate { get; set; }
    public bool Matched { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    // 64-character hex SHA-256 of the salted ic_did cookie; never store the raw cookie or an IP.
    public string DeviceHash { get; set; } = string.Empty;

    public ServiceWindow? ServiceWindow { get; set; }
}
