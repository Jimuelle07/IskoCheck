namespace IskoCheck.Web.Models;

public class ServiceWindow
{
    public int Id { get; set; }
    public int OfficeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>Non-identifying role label, not a person's name </summary>
    public string RoleLabel { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    // Gives a way to access details about the Office when the object is loaded
    public Office? Office { get; set; }
}