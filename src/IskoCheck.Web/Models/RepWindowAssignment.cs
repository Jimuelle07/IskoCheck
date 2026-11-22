namespace IskoCheck.Web.Models;

public class RepWindowAssignment
{
    public string UserId { get; set; } = string.Empty;
    public int ServiceWindowId { get; set; }
    public ApplicationUser? User { get; set; }
    public ServiceWindow? ServiceWindow { get; set; }
}