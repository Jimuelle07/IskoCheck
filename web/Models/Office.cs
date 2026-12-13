namespace IskoCheck.Web.Models;

public class Office
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public OfficeKind Kind { get; set; }
    public string? Building { get; set; }

    // Free text such as "Tue–Sat, 8:00 AM–5:00 PM"; null shows SystemSettings.DefaultOfficeHours.
    public string? Hours { get; set; }
    public string? ContactNumber { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    public ICollection<ServiceWindow> Windows { get; set; } = new List<ServiceWindow>();
}