using IskoCheck.Web.Models;
using System.ComponentModel.DataAnnotations;

namespace IskoCheck.Web.ViewModels.Admin
{
    public class SuspensionCreateViewModel
    {
        [Required]
        public SuspensionSource SourceKind { get; set; }

        [Required]
        [StringLength(500)]
        public string SourceUrl { get; set; } = string.Empty;

        [Required]
        [StringLength(300)]
        public string Title { get; set; } = string.Empty;

        [Required]
        public SuspensionType Type { get; set; }

        public DateTime StartsAt { get; set; }

        public DateTime EndsAt { get; set; }
    }
}
