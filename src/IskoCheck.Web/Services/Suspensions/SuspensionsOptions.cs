namespace IskoCheck.Web.Services.Suspensions;

using IskoCheck.Web.Models;

/// <summary>
/// Typed options bound from the "Suspensions" configuration section.
/// Injected into SuspensionPollingService (interval + sources) and
/// SuspensionClassifier (keyword lists) via IOptions&lt;SuspensionsOptions&gt;.
/// </summary>
public class SuspensionsOptions
{
    public const string SectionName = "Suspensions";

    /// <summary>Poller interval in minutes. Default 10 (D5).</summary>
    public int PollMinutes { get; set; } = 10;

    /// <summary>Official sources the poller fetches.</summary>
    public List<SuspensionSourceEntry> Sources { get; set; } = [];

    /// <summary>Case-insensitive keyword lists for the classifier.</summary>
    public SuspensionKeywords Keywords { get; set; } = new();
}

/// <summary>One entry in the Sources array.</summary>
public class SuspensionSourceEntry
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Maps to the <see cref="SuspensionSource"/> enum (Pup, DepEd, Malacanang).</summary>
    public SuspensionSource SourceKind { get; set; }

    public string Url { get; set; } = string.Empty;

    /// <summary>Rss or Html — determines which parser the poller uses.</summary>
    public SourceFormat Format { get; set; }

    /// <summary>CSS selector for item links; used only when Format is Html.</summary>
    public string? ItemSelector { get; set; }

    /// <summary>Defaults to true so a source is active unless explicitly disabled.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>The three keyword lists the classifier matches against.</summary>
public class SuspensionKeywords
{
    public List<string> Suspension { get; set; } = [];
    public List<string> Area { get; set; } = [];
    public List<string> Level { get; set; } = [];
}

/// <summary>Feed format: RSS/Atom parsed with SyndicationFeed, or HTML parsed with AngleSharp.</summary>
public enum SourceFormat
{
    Rss,
    Html
}