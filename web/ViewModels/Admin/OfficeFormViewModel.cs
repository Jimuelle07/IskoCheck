using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Localization;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;

namespace IskoCheck.Web.ViewModels.Admin;

public class OfficeFormViewModel : IValidatableObject
{
    [Required, StringLength(120), Display(Name = "Name")]
    public string Name { get; set; } = string.Empty;

    [Required, EnumDataType(typeof(OfficeKind)), Display(Name = "Kind")]
    public OfficeKind? Kind { get; set; }

    [StringLength(120), Display(Name = "Building")]
    public string? Building { get; set; }

    [StringLength(120), Display(Name = "Office hours")]
    public string? Hours { get; set; }

    [StringLength(80), Display(Name = "Contact number")]
    public string? ContactNumber { get; set; }

    [Range(-90.0, 90.0, ErrorMessage = "Latitude must be between -90 and 90.")]
    [Display(Name = "Latitude")]
    public decimal? Latitude { get; set; }

    [Range(-180.0, 180.0, ErrorMessage = "Longitude must be between -180 and 180.")]
    [Display(Name = "Longitude")]
    public decimal? Longitude { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Sort order cannot be negative.")]
    [Display(Name = "Sort order")]
    public int SortOrder { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // MVC supplies request services; a bare ValidationContext (unit tests) falls back to English.
        var localizer = validationContext.GetService(typeof(IStringLocalizer<OfficeFormViewModel>)) as IStringLocalizer;
        string Text(string english) => localizer?[english].Value ?? english;

        if (Latitude.HasValue != Longitude.HasValue)
            yield return new ValidationResult(
                Text("Enter both latitude and longitude, or leave both empty."),
                [nameof(Latitude), nameof(Longitude)]);

        if (Latitude is { } lat && Longitude is { } lng && !CampusBounds.Contains(lat, lng))
            yield return new ValidationResult(Text("Pick a location inside the PUP Main Campus."), [nameof(Latitude)]);
    }

    public static OfficeFormViewModel From(Office o) => new()
    {
        Name = o.Name,
        Kind = o.Kind,
        Building = o.Building,
        Hours = o.Hours,
        ContactNumber = o.ContactNumber,
        Latitude = o.Latitude,
        Longitude = o.Longitude,
        SortOrder = o.SortOrder
    };

    public void ApplyTo(Office o)
    {
        o.Name = Name.Trim();
        o.Kind = Kind!.Value;
        o.Building = string.IsNullOrWhiteSpace(Building) ? null : Building.Trim();
        o.Hours = string.IsNullOrWhiteSpace(Hours) ? null : Hours.Trim();
        o.ContactNumber = string.IsNullOrWhiteSpace(ContactNumber) ? null : ContactNumber.Trim();
        o.Latitude = Latitude;
        o.Longitude = Longitude;
        o.SortOrder = SortOrder;
    }
}
