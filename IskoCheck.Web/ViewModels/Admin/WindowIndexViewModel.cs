using Microsoft.AspNetCore.Mvc.Rendering;
using System.Collections.Generic;

namespace IskoCheck.Web.ViewModels.Admin;

public class WindowIndexViewModel
{
    public int? OfficeId { get; set; }
    public List<SelectListItem> Offices { get; set; } = new();
    public List<WindowListItemViewModel> Windows { get; set; } = new();
}