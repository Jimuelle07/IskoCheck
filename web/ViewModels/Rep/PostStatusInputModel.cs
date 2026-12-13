using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using IskoCheck.Web.Models;

namespace IskoCheck.Web.ViewModels.Rep;

public class PostStatusInputModel
{
    [Required]
    public int ServiceWindowId { get; set; }

    // Nullable so a missing value fails [Required]; EnumDataType rejects numeric values outside the enum (e.g. State=7).
    [Required(ErrorMessage = "Choose Open, Limited or Closed.")]
    [EnumDataType(typeof(WindowState))]
    public WindowState? State { get; set; }

    [StringLength(140)]
    public string? Note { get; set; }

    public bool CutoffReached { get; set; }

    [BindNever]
    public string CurrentStatusText { get; set; } = "No post yet today";
}
