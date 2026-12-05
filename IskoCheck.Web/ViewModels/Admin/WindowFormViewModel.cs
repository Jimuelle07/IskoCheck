using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace IskoCheck.Web.ViewModels.Admin;

public class WindowFormViewModel
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose an office.")]
    [Display(Name = "Office")]
    public int OfficeId { get; set; }

    [Required]
    [StringLength(120)]
    [Display(Name = "Window name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(300)]
    [Display(Name = "Description (optional)")]
    public string? Description { get; set; }

    /// <summary>Non-identifying role label, not a person's name</summary>
    [Required]
    [StringLength(60)]
    [Display(Name = "Role label")]
    public string RoleLabel { get; set; } = string.Empty;

    [Display(Name = "Sort order")]
    public int SortOrder { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    [BindNever, ValidateNever]
    public List<SelectListItem> Offices { get; set; } = new();

    public static WindowFormViewModel From(ServiceWindow window) => new()
    {
        OfficeId = window.OfficeId,
        Name = window.Name,
        Description = window.Description,
        RoleLabel = window.RoleLabel,
        SortOrder = window.SortOrder,
        IsActive = window.IsActive
    };

    public void ApplyTo(ServiceWindow window)
    {
        window.OfficeId = OfficeId;
        window.Name = Name.Trim();
        window.Description = Description?.Trim();
        window.RoleLabel = RoleLabel.Trim();
        window.SortOrder = SortOrder;
        window.IsActive = IsActive;
    }
}