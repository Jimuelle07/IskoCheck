namespace IskoCheck.Web.Models;

public class Office
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public OfficeKind Kind { get; set; }
    public string Building { get; set; } = string.Empty;
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    public ICollection<ServiceWindow> Windows { get; set; } = new List<ServiceWindow>();
}