namespace IskoCheck.Web.ViewModels.Admin;

// One office and its assignable windows, rendered as a checkbox group in the window picker.
public class WindowPickerGroup
{
    public string OfficeName { get; set; } = string.Empty;

    public List<WindowPickerOption> Windows { get; set; } = new();
}
