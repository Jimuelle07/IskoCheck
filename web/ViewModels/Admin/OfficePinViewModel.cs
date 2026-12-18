using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Localization;
using IskoCheck.Web.Services;

namespace IskoCheck.Web.ViewModels.Admin;

public class OfficePinViewModel : IValidatableObject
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

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!CampusBounds.Contains(Latitude, Longitude))
        {
            // MVC supplies request services; a bare ValidationContext falls back to English.
            var localizer = validationContext.GetService(typeof(IStringLocalizer<OfficePinViewModel>)) as IStringLocalizer;
            const string message = "Pick a location inside the PUP Main Campus.";
            yield return new ValidationResult(localizer?[message].Value ?? message, [nameof(Latitude)]);
        }
    }
}
