namespace IskoCheck.Web.Services.Suspensions;

using IskoCheck.Web.Models;

/// <summary>
/// Options bound from the "Suspensions" section and injected into the poller and classifier.
/// </summary>
public class SuspensionsOptions
{
    public const string SectionName = "Suspensions";

    /// <summary>Poll interval in minutes. Defaults to 10.</summary>
    public int PollMinutes { get; set; } = 10;

    /// <summary>Official sources fetched by the poller.</summary>
    public List<SuspensionSourceEntry> Sources { get; set; } = [];
    /// <summary>Case-insensitive keyword lists used by the classifier.</summary>
    public SuspensionKeywords Keywords { get; set; } = new();
}

/// <summary>One configured source entry.</summary>
public class SuspensionSourceEntry
{
    public string Name { get; set; } = string.Empty;
    /// <summary>Maps to the SuspensionSource enum (Pup, DepEd, Malacanang).</summary>
    public SuspensionSource SourceKind { get; set; }
    public string Url { get; set; } = string.Empty;
    /// <summary>RSS or HTML; determines which parser the poller uses.</summary>
    public SourceFormat Format { get; set; }
    /// <summary>CSS selector for item links, used only for HTML sources.</summary>
    public string? ItemSelector { get; set; }
    /// <summary>Defaults to true unless explicitly disabled.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Three keyword lists matched by the classifier.</summary>
public class SuspensionKeywords
{
    public List<string> Suspension { get; set; } = [];
    public List<string> Area { get; set; } = [];
    public List<string> Level { get; set; } = [];
}

/// <summary>RSS/Atom parsed with SyndicationFeed, or HTML parsed with AngleSharp.</summary>
public enum SourceFormat
{
    Rss,
    Html
}