using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Localization;

namespace IskoCheck.Web.Services;

// Attributes without an ErrorMessage use framework text the localizer never sees. Giving them their
// English template routes them through the data-annotations localizer like any explicit message.
public sealed class DefaultValidationMessages : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        foreach (var attribute in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
        {
            if (attribute.ErrorMessage is not null || attribute.ErrorMessageResourceName is not null)
                continue;
            attribute.ErrorMessage = attribute switch
            {
                RequiredAttribute => "The {0} field is required.",
                StringLengthAttribute { MinimumLength: > 0 } => "The field {0} must be a string with a minimum length of {2} and a maximum length of {1}.",
                StringLengthAttribute => "The field {0} must be a string with a maximum length of {1}.",
                EmailAddressAttribute => "The {0} field is not a valid e-mail address.",
                RangeAttribute => "The field {0} must be between {1} and {2}.",
                _ => null
            };
        }
    }
}

// Model-specific resx first (field names, custom messages), then SharedResource (the generic templates above).
public sealed class FallbackStringLocalizer(IStringLocalizer primary, IStringLocalizer fallback) : IStringLocalizer
{
    public LocalizedString this[string name] => Pick(primary[name], fallback, name, []);

    public LocalizedString this[string name, params object[] arguments] => Pick(primary[name, arguments], fallback, name, arguments);

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
        primary.GetAllStrings(includeParentCultures).Concat(fallback.GetAllStrings(includeParentCultures));

    private static LocalizedString Pick(LocalizedString found, IStringLocalizer fallback, string name, object[] arguments) =>
        found.ResourceNotFound ? fallback[name, arguments] : found;
}
