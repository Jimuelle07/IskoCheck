namespace IskoCheck.Web.ViewModels.Admin;

public class UserListItemViewModel
{
    public string Id { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    // Comma-joined role names, or "—" when the user has no role.
    public string Roles { get; set; } = string.Empty;

    // Only reps get window assignments, so only they show the "Windows" action.
    public bool IsOfficeRep { get; set; }

    public bool IsActive { get; set; }

    // "Office · Window" labels of the user's assignments, in office then window order.
    public List<string> Windows { get; set; } = new();
}
