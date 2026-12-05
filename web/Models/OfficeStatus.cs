namespace IskoCheck.Web.Models;

// Append-only: a rep post inserts a row; the app never updates or deletes one.
public class OfficeStatus
{
    public int Id { get; set; }
    public int ServiceWindowId { get; set; }
    public WindowState State { get; set; }
    public string? Note { get; set; }
    public bool CutoffReached { get; set; }
    public DateTime PostedAtUtc { get; set; }
    public DateOnly ServiceDate { get; set; }

    // Internal audit only: never copy this or the user into a public view model (FR-013).
    public string PostedByUserId { get; set; } = string.Empty;

    // Copied from ServiceWindow.RoleLabel at post time so the public label never changes retroactively.
    public string RoleLabelSnapshot { get; set; } = string.Empty;

    public ServiceWindow? ServiceWindow { get; set; }
    public ApplicationUser? PostedByUser { get; set; }
}
