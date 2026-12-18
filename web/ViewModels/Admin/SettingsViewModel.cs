using System.ComponentModel.DataAnnotations;
using IskoCheck.Web.Models;
using Microsoft.Extensions.Localization;

namespace IskoCheck.Web.ViewModels.Admin;

public class SettingsViewModel : IValidatableObject
{
    private const string EndBeforeStartMessage = "Service hours end must be later than the start.";

    [Display(Name = "Staleness threshold (minutes)")]
    [Range(30, 720, ErrorMessage = "The staleness threshold must be between 30 and 720 minutes.")]
    public int StalenessThresholdMinutes { get; set; } = 240;

    [Display(Name = "Service hours start")]
    [DisplayFormat(DataFormatString = "{0:HH:mm}", ApplyFormatInEditMode = true)]
    public TimeOnly ServiceHoursStart { get; set; } = new(8, 0);

    [Display(Name = "Service hours end")]
    [DisplayFormat(DataFormatString = "{0:HH:mm}", ApplyFormatInEditMode = true)]
    public TimeOnly ServiceHoursEnd { get; set; } = new(17, 0);

    [Display(Name = "Service days")]
    [Required, StringLength(40)]
    public string ServiceDays { get; set; } = SystemSettings.DefaultServiceDays;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ServiceHoursEnd <= ServiceHoursStart)
        {
            // MVC validation supplies request services; plain Validator calls (unit tests) do not.
            var localizer = validationContext.GetService(typeof(IStringLocalizer<SettingsViewModel>)) as IStringLocalizer<SettingsViewModel>;
            yield return new ValidationResult(
                localizer?[EndBeforeStartMessage].Value ?? EndBeforeStartMessage,
                new[] { nameof(ServiceHoursEnd) });
        }
    }

    public static SettingsViewModel From(SystemSettings s) => new()
    {
        StalenessThresholdMinutes = s.StalenessThresholdMinutes,
        ServiceHoursStart = s.ServiceHoursStart,
        ServiceHoursEnd = s.ServiceHoursEnd,
        ServiceDays = s.ServiceDays
    };
}