using System.ComponentModel.DataAnnotations;

namespace IskoCheck.Web.ViewModels;

public class CreateRepViewModel
{
    [Required, EmailAddress, StringLength(256), Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    // No length rule here: Identity's password validators are the only source of password rules.
    [Required, DataType(DataType.Password), Display(Name = "Initial password")]
    public string Password { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Display(Name = "Confirm initial password")]
    [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
