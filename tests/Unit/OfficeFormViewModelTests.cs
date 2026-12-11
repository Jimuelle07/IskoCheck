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

    [Fact]
    public void Accepts_a_complete_office()
    {
        Assert.Empty(Validate(Valid()));
    }

    [Fact]
    public void Accepts_coordinates_on_the_boundary()
    {
        var model = Valid();
        model.Latitude = CampusBounds.South;
        model.Longitude = CampusBounds.West;
        Assert.Empty(Validate(model));

        model.Latitude = CampusBounds.North;
        model.Longitude = CampusBounds.East;

        Assert.Empty(Validate(model));
    }

    [Theory]
    [InlineData(90.000001, 121.0)]
    [InlineData(-91.0, 121.0)]
    [InlineData(14.5, 180.000001)]
    [InlineData(14.5, -181.0)]
    [InlineData(14.5, 121.0)]
    public void Rejects_out_of_range_coordinates(double lat, double lng)
    {
        var model = Valid();
        model.Latitude = (decimal)lat;
        model.Longitude = (decimal)lng;

        Assert.NotEmpty(Validate(model));
    }

    [Fact]
    public void Rejects_missing_required_fields()
    {
        var results = Validate(new OfficeFormViewModel { Latitude = null, Longitude = null });

        var failed = results.SelectMany(r => r.MemberNames).ToHashSet();
        Assert.Contains(nameof(OfficeFormViewModel.Name), failed);
        Assert.Contains(nameof(OfficeFormViewModel.Kind), failed);
    }

    [Fact]
    public void Rejects_an_undefined_kind()
    {
        var model = Valid();
        model.Kind = (OfficeKind)99;

        Assert.NotEmpty(Validate(model));
    }

    [Fact]
    public void Rejects_a_negative_sort_order()
    {
        var model = Valid();
        model.SortOrder = -1;

        Assert.NotEmpty(Validate(model));
    }

    [Fact]
    public void ApplyTo_trims_text_and_keeps_IsActive()
    {
        var model = Valid();
        model.Name = "  Registrar  ";
        model.Building = " Main Building ";
        var office = new Office { IsActive = false };

        model.ApplyTo(office);

        Assert.Equal("Registrar", office.Name);
        Assert.Equal("Main Building", office.Building);
        Assert.False(office.IsActive);
    }

    [Fact]
    public void Accepts_unknown_location_and_preserves_nulls()
    {
        var model = Valid();
        model.Building = null;
        model.Latitude = null;
        model.Longitude = null;

        Assert.Empty(Validate(model));
        var office = new Office();
        model.ApplyTo(office);
        Assert.Null(office.Building);
        Assert.Null(office.Latitude);
        Assert.Null(office.Longitude);

        var restored = OfficeFormViewModel.From(office);
        Assert.Null(restored.Building);
        Assert.Null(restored.Latitude);
        Assert.Null(restored.Longitude);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rejects_a_partial_coordinate_pair(bool latitudeOnly)
    {
        var model = Valid();
        model.Latitude = latitudeOnly ? CampusBounds.CenterLat : null;
        model.Longitude = latitudeOnly ? null : CampusBounds.CenterLng;

        var result = Assert.Single(Validate(model));
        Assert.Equal("Enter both latitude and longitude, or leave both empty.", result.ErrorMessage);
        Assert.Contains(nameof(OfficeFormViewModel.Latitude), result.MemberNames);
        Assert.Contains(nameof(OfficeFormViewModel.Longitude), result.MemberNames);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ApplyTo_normalizes_blank_building_to_null(string building)
    {
        var model = Valid();
        model.Building = building;
        var office = new Office();

        model.ApplyTo(office);

        Assert.Null(office.Building);
    }
}
