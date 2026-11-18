namespace IskoCheck.Web.ViewModels;

public class UserListItemViewModel
{
    public string Id { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    // Comma-joined role names, or "—" when the user has no role.
    public string Roles { get; set; } = string.Empty;

    public bool IsActive { get; set; }
}
