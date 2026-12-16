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

    [Test]
    public void Defaults_are_240_minutes_and_0800_to_1700()
    {
        var model = new SettingsViewModel();

        Assert.That(model.StalenessThresholdMinutes, Is.EqualTo(240));
        Assert.That(model.ServiceHoursStart, Is.EqualTo(new TimeOnly(8, 0)));
        Assert.That(model.ServiceHoursEnd, Is.EqualTo(new TimeOnly(17, 0)));
    }

    [TestCase(30)]
    [TestCase(240)]
    [TestCase(720)]
    public void Accepts_threshold_inside_the_range(int minutes)
    {
        var model = new SettingsViewModel { StalenessThresholdMinutes = minutes };

        Assert.That(Validate(model), Is.Empty);
    }

    [TestCase(0)]
    [TestCase(29)]
    [TestCase(721)]
    public void Rejects_threshold_outside_the_range(int minutes)
    {
        var model = new SettingsViewModel { StalenessThresholdMinutes = minutes };

        Assert.That(Validate(model), Is.Not.Empty);
    }

    [Test]
    public void Rejects_service_hours_that_end_before_they_start()
    {
        var model = new SettingsViewModel
        {
            ServiceHoursStart = new TimeOnly(17, 0),
            ServiceHoursEnd = new TimeOnly(8, 0)
        };

        Assert.That(Validate(model), Is.Not.Empty);
    }
}