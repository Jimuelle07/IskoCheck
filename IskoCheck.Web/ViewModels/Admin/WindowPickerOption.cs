namespace IskoCheck.Web.ViewModels.Admin;

public class WindowPickerOption
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    // The window or its office is inactive; it is listed only because the user already holds it.
    public bool IsInactive { get; set; }

    public bool Selected { get; set; }
}
