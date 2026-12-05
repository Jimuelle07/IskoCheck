using System.ComponentModel.DataAnnotations;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Admin;

public class SettingsViewModelTests
{
    private static List<ValidationResult> Validate(SettingsViewModel model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    [Fact]
    public void Defaults_are_240_minutes_and_0800_to_1700()
    {
        var model = new SettingsViewModel();

        Assert.Equal(240, model.StalenessThresholdMinutes);
        Assert.Equal(new TimeOnly(8, 0), model.ServiceHoursStart);
        Assert.Equal(new TimeOnly(17, 0), model.ServiceHoursEnd);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(240)]
    [InlineData(720)]
    public void Accepts_threshold_inside_the_range(int minutes)
    {
        var model = new SettingsViewModel { StalenessThresholdMinutes = minutes };

        Assert.Empty(Validate(model));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(29)]
    [InlineData(721)]
    public void Rejects_threshold_outside_the_range(int minutes)
    {
        var model = new SettingsViewModel { StalenessThresholdMinutes = minutes };

        Assert.NotEmpty(Validate(model));
    }

    [Fact]
    public void Rejects_service_hours_that_end_before_they_start()
    {
        var model = new SettingsViewModel
        {
            ServiceHoursStart = new TimeOnly(17, 0),
            ServiceHoursEnd = new TimeOnly(8, 0)
        };

        Assert.NotEmpty(Validate(model));
    }
}