using IskoCheck.Web.Models;

namespace IskoCheck.Web.ViewModels.Admin
{
    public class SuspensionRowViewModel
    {
        public SuspensionSource SourceKind { get; set; }

        public string SourceUrl { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public SuspensionType Type { get; set; }

        public DateTime StartsAtUtc { get; set; }

        public DateTime EndsAtUtc { get; set; }

        public DateTime StartsAtManila { get; set; }

        public DateTime EndsAtManila { get; set; }

        public DateTime PublishedAtUtc { get; set; }

        public SuspensionOrigin Origin { get; set; }

    }
}
