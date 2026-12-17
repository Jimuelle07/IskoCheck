namespace IskoCheck.Web.Models;

/// <summary>
/// One official announcement that classes, work or both are suspended for a Manila day.
/// Add-only: the application has no edit or delete path. Global: not tied to any office
/// and deliberately unconnected to SystemSettings.
/// </summary>
public class Suspension
{
    public int Id { get; set; }
    public SuspensionSource SourceKind { get; set; }

    // Absolute https URL of the source.
    public string SourceUrl { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public SuspensionType Type { get; set; }

    /// <summary>UTC start of the effective Manila day.</summary>
    public DateTime StartsAtUtc { get; set; }

    /// <summary>UTC end of the effective Manila day.</summary>
    public DateTime EndsAtUtc { get; set; }

    /// <summary>Publish time at the source.</summary>
    public DateTime PublishedAtUtc { get; set; }

    /// <summary>When the record was ingested.</summary>
    public DateTime IngestedAtUtc { get; set; }

    public SuspensionOrigin Origin { get; set; }

    /// <summary>128-character unique deduplication hash; duplicate ingests are skipped.</summary>
    public string ExternalId { get; set; } = string.Empty;
}