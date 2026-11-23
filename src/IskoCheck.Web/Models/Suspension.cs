namespace IskoCheck.Web.Models;

/// <summary>
/// One official announcement that classes, work or both are suspended
/// for a Manila day. Add-only: the application has no edit or delete path
/// (FR-008). Global: not tied to any office, and deliberately unconnected
/// to SystemSettings.
/// </summary>
public class Suspension
{
    public int Id { get; set; }
    public SuspensionSource SourceKind { get; set; }

    /// <summary>Absolute https URL of the source.</summary>
    public string SourceUrl { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public SuspensionType Type { get; set; }

    /// <summary>UTC. Start of the effective Manila day.</summary>
    public DateTime StartsAtUtc { get; set; }

    /// <summary>UTC. End of the effective Manila day.</summary>
    public DateTime EndsAtUtc { get; set; }

    /// <summary>UTC. Publish time at the source.</summary>
    public DateTime PublishedAtUtc { get; set; }

    /// <summary>UTC. When the record was ingested.</summary>
    public DateTime IngestedAtUtc { get; set; }

    public SuspensionOrigin Origin { get; set; }

    /// <summary>
    /// Deduplication key: a 128-character hash (nvarchar(128), unique).
    /// A duplicate ingest is skipped when this value already exists.
    /// </summary>
    public string ExternalId { get; set; } = string.Empty;
}