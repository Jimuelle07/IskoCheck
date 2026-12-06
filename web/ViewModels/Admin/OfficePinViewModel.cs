using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace IskoCheck.Web.ViewModels.Admin;

public class OfficePinViewModel
{
    [BindNever]
    public int OfficeId { get; set; }

    [BindNever]
    public string OfficeName { get; set; } = string.Empty;

    [BindRequired, Required(ErrorMessage = "Latitude is required.")]
    [Range(-90.0, 90.0, ErrorMessage = "Latitude must be between -90 and 90.")]
    [Display(Name = "Latitude")]
    public decimal Latitude { get; set; }

    [BindRequired, Required(ErrorMessage = "Longitude is required.")]
    [Range(-180.0, 180.0, ErrorMessage = "Longitude must be between -180 and 180.")]
    [Display(Name = "Longitude")]
    public decimal Longitude { get; set; }
}
