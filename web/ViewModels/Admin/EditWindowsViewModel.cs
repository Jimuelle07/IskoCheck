using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace IskoCheck.Web.ViewModels.Admin;

public class EditWindowsViewModel
{
    // Display only; the user is identified by the route id, never by a posted field.
    [BindNever, ValidateNever]
    public string Email { get; set; } = string.Empty;

    public List<int> WindowIds { get; set; } = new();

    [BindNever, ValidateNever]
    public List<WindowPickerGroup> AvailableWindows { get; set; } = new();
}
