using System.ComponentModel.DataAnnotations;
using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels;
using IskoCheck.Web.ViewModels.Admin;

public class OfficeFormViewModelTests
{
    private static OfficeFormViewModel Valid() => new()
    {
        Name = "Registrar",
        Kind = OfficeKind.Registrar,
        Building = "Main Building",
        Latitude = 14.598100m,
        Longitude = 121.011200m,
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

    [Theory]
    [InlineData(14.5959, 121.0040)]
    [InlineData(14.5999, 121.0130)]
    public void Accepts_coordinates_on_the_boundary(double lat, double lng)
    {
        var model = Valid();
        model.Latitude = (decimal)lat;
        model.Longitude = (decimal)lng;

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
        Assert.Contains(nameof(OfficeFormViewModel.Building), failed);
        Assert.Contains(nameof(OfficeFormViewModel.Latitude), failed);
        Assert.Contains(nameof(OfficeFormViewModel.Longitude), failed);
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
}
