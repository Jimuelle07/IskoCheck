using System.ComponentModel.DataAnnotations;
using IskoCheck.Web.Models;
using IskoCheck.Web.Services;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Admin;

public class OfficeFormViewModelTests
{
    private static OfficeFormViewModel Valid() => new()
    {
        Name = "Registrar",
        Kind = OfficeKind.Registrar,
        Building = "Main Building",
        Latitude = CampusBounds.CenterLat,
        Longitude = CampusBounds.CenterLng,
        SortOrder = 1
    };

    private static List<ValidationResult> Validate(OfficeFormViewModel model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    [Test]
    public void Accepts_a_complete_office()
    {
        Assert.That(Validate(Valid()), Is.Empty);
    }

    [Test]
    public void Accepts_coordinates_on_the_boundary()
    {
        var model = Valid();
        model.Latitude = CampusBounds.South;
        model.Longitude = CampusBounds.West;
        Assert.That(Validate(model), Is.Empty);

        model.Latitude = CampusBounds.North;
        model.Longitude = CampusBounds.East;

        Assert.That(Validate(model), Is.Empty);
    }

    [TestCase(90.000001, 121.0)]
    [TestCase(-91.0, 121.0)]
    [TestCase(14.5, 180.000001)]
    [TestCase(14.5, -181.0)]
    [TestCase(14.5, 121.0)]
    public void Rejects_out_of_range_coordinates(double lat, double lng)
    {
        var model = Valid();
        model.Latitude = (decimal)lat;
        model.Longitude = (decimal)lng;

        Assert.That(Validate(model), Is.Not.Empty);
    }

    [Test]
    public void Rejects_missing_required_fields()
    {
        var results = Validate(new OfficeFormViewModel { Latitude = null, Longitude = null });

        var failed = results.SelectMany(r => r.MemberNames).ToHashSet();
        Assert.That(failed, Does.Contain(nameof(OfficeFormViewModel.Name)));
        Assert.That(failed, Does.Contain(nameof(OfficeFormViewModel.Kind)));
    }

    [Test]
    public void Rejects_an_undefined_kind()
    {
        var model = Valid();
        model.Kind = (OfficeKind)99;

        Assert.That(Validate(model), Is.Not.Empty);
    }

    [Test]
    public void Rejects_a_negative_sort_order()
    {
        var model = Valid();
        model.SortOrder = -1;

        Assert.That(Validate(model), Is.Not.Empty);
    }

    [Test]
    public void ApplyTo_trims_text_and_keeps_IsActive()
    {
        var model = Valid();
        model.Name = "  Registrar  ";
        model.Building = " Main Building ";
        var office = new Office { IsActive = false };

        model.ApplyTo(office);

        Assert.That(office.Name, Is.EqualTo("Registrar"));
        Assert.That(office.Building, Is.EqualTo("Main Building"));
        Assert.That(office.IsActive, Is.False);
    }

    [Test]
    public void Accepts_unknown_location_and_preserves_nulls()
    {
        var model = Valid();
        model.Building = null;
        model.Latitude = null;
        model.Longitude = null;

        Assert.That(Validate(model), Is.Empty);
        var office = new Office();
        model.ApplyTo(office);
        Assert.That(office.Building, Is.Null);
        Assert.That(office.Latitude, Is.Null);
        Assert.That(office.Longitude, Is.Null);

        var restored = OfficeFormViewModel.From(office);
        Assert.That(restored.Building, Is.Null);
        Assert.That(restored.Latitude, Is.Null);
        Assert.That(restored.Longitude, Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Rejects_a_partial_coordinate_pair(bool latitudeOnly)
    {
        var model = Valid();
        model.Latitude = latitudeOnly ? CampusBounds.CenterLat : null;
        model.Longitude = latitudeOnly ? null : CampusBounds.CenterLng;

        var results = Validate(model);
        Assert.That(results, Has.Exactly(1).Items);
        var result = results.Single();
        Assert.That(result.ErrorMessage, Is.EqualTo("Enter both latitude and longitude, or leave both empty."));
        Assert.That(result.MemberNames, Does.Contain(nameof(OfficeFormViewModel.Latitude)));
        Assert.That(result.MemberNames, Does.Contain(nameof(OfficeFormViewModel.Longitude)));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void ApplyTo_normalizes_blank_building_to_null(string building)
    {
        var model = Valid();
        model.Building = building;
        var office = new Office();

        model.ApplyTo(office);

        Assert.That(office.Building, Is.Null);
    }
}
