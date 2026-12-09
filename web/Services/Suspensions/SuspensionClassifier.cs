namespace IskoCheck.Web.Services.Suspensions;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IskoCheck.Web.Models;

/// <summary>
/// Decides whether one feed item is an official suspension, applying the three
/// conditions in F-004 with the case-insensitive keyword lists from
/// <see cref="SuspensionsOptions.Keywords"/>. It performs no network or database
/// work and never reads the clock: the effective day comes from the item text
/// and the publish instant.
/// </summary>
public class SuspensionClassifier
{
    // Documented type words from F-004: whole-word "work" and whole-word
    // "class"/"classes", so "homework", "network", "classroom" and
    // "classification" do not count. "government work" does count.
    private static readonly Regex WorkTerm = new(@"\bworks?\b", RegexOptions.CultureInvariant);
    private static readonly Regex ClassTerm = new(@"\bclass(?:es)?\b", RegexOptions.CultureInvariant);

    /// <summary>Fixed Asia/Manila offset used by the project (D7).</summary>
    private static readonly TimeSpan ManilaOffset = TimeSpan.FromHours(8);

    private readonly SuspensionKeywords _keywords;

    public SuspensionClassifier(SuspensionKeywords keywords)
    {
        _keywords = keywords ?? throw new ArgumentNullException(nameof(keywords));
    }

    /// <summary>
    /// Classifies a feed item. Returns a non-suspension result when any required
    /// condition fails, otherwise the fields the poller needs to build a
    /// <see cref="Suspension"/> row.
    /// </summary>
    public SuspensionClassification Classify(
        string itemText,
        string itemLink,
        DateTime publishedAtUtc,
        SuspensionSource sourceKind)
    {
        // Searchable text is the item title only for now (plan decision 3);
        // the link is hashed, never searched.
        var searchable = (itemText ?? string.Empty).ToLowerInvariant();

        // (a) A suspension term is required for every source.
        if (!ContainsAny(searchable, _keywords.Suspension))
            return SuspensionClassification.NotSuspension("no suspension term");

        // (b) An area term is required for every source.
        if (!ContainsAny(searchable, _keywords.Area))
            return SuspensionClassification.NotSuspension("no area term");

        // (c) A level term is required for DepEd and Malacanang only; PUP is exempt.
        if (sourceKind is SuspensionSource.DepEd or SuspensionSource.Malacanang
            && !ContainsAny(searchable, _keywords.Level))
        {
            return SuspensionClassification.NotSuspension("no level term for this source");
        }

        var publishDay = ToManilaDate(publishedAtUtc);
        var effectiveDay = ResolveEffectiveDay(publishDay, searchable);

        return new SuspensionClassification
        {
            IsSuspension = true,
            Type = DeriveType(searchable),
            EffectiveDay = effectiveDay,
            StartsAtUtc = StartOfManilaDayUtc(effectiveDay),
            EndsAtUtc = EndOfManilaDayUtc(effectiveDay),
            ExternalId = ComputeExternalId(itemLink)
        };
    }

    private static bool ContainsAny(string text, List<string> keywords)
    {
        foreach (var keyword in keywords)
        {
            if (string.IsNullOrWhiteSpace(keyword))
                continue;

            if (text.Contains(keyword.Trim().ToLowerInvariant(), StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Type order from F-004: both work and class terms give
    /// <see cref="SuspensionType.ClassesAndWork"/>, work only gives
    /// <see cref="SuspensionType.Work"/>, otherwise <see cref="SuspensionType.Classes"/>.
    /// </summary>
    private static SuspensionType DeriveType(string lowerText)
    {
        var hasWork = WorkTerm.IsMatch(lowerText);
        var hasClass = ClassTerm.IsMatch(lowerText);

        if (hasWork && hasClass)
            return SuspensionType.ClassesAndWork;

        return hasWork ? SuspensionType.Work : SuspensionType.Classes;
    }

    private static DateOnly ToManilaDate(DateTime publishedAtUtc)
    {
        var utc = DateTime.SpecifyKind(publishedAtUtc, DateTimeKind.Utc);
        return DateOnly.FromDateTime(utc.Add(ManilaOffset));
    }

    /// <summary>
    /// Publish day by default; next day when the text says "tomorrow" or "bukas",
    /// or names the day after the publish day explicitly.
    /// </summary>
    private static DateOnly ResolveEffectiveDay(DateOnly publishDay, string lowerText)
    {
        if (lowerText.Contains("tomorrow", StringComparison.Ordinal)
            || lowerText.Contains("bukas", StringComparison.Ordinal))
        {
            return publishDay.AddDays(1);
        }

        var nextDay = publishDay.AddDays(1);
        return MentionsDate(lowerText, nextDay) ? nextDay : publishDay;
    }

    /// <summary>
    /// True when the text names the given date as "Mon 30" or "30 Mon",
    /// with an optional period after the month.
    /// </summary>
    private static bool MentionsDate(string lowerText, DateOnly date)
    {
        var abbreviation = date.ToString("MMM", CultureInfo.InvariantCulture)
            .TrimEnd('.')
            .ToLowerInvariant();
        var fullName = date.ToString("MMMM", CultureInfo.InvariantCulture).ToLowerInvariant();
        var month = $"(?:{Regex.Escape(abbreviation)}|{Regex.Escape(fullName)})\\.?";

        var monthFirst = new Regex($@"\b{month}\s*{date.Day}\b", RegexOptions.CultureInvariant);
        var dayFirst = new Regex($@"\b{date.Day}\s+{month}\b", RegexOptions.CultureInvariant);

        return monthFirst.IsMatch(lowerText) || dayFirst.IsMatch(lowerText);
    }

    /// <summary>00:00 Manila on the given day, as a UTC instant (16:00Z the previous date).</summary>
    private static DateTime StartOfManilaDayUtc(DateOnly day) =>
        DateTime.SpecifyKind(
            day.ToDateTime(TimeOnly.MinValue).Subtract(ManilaOffset), DateTimeKind.Utc);

    /// <summary>00:00 Manila on the following day, as a UTC instant (end is exclusive).</summary>
    private static DateTime EndOfManilaDayUtc(DateOnly day) =>
        DateTime.SpecifyKind(
            day.AddDays(1).ToDateTime(TimeOnly.MinValue).Subtract(ManilaOffset), DateTimeKind.Utc);

    /// <summary>Stable deduplication key: lowercase hex SHA-256 of the item link.</summary>
    private static string ComputeExternalId(string itemLink)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(itemLink ?? string.Empty));
        return Convert.ToHexStringLower(bytes);
    }
}

/// <summary>The classifier's decision for one feed item.</summary>
public class SuspensionClassification
{
    public bool IsSuspension { get; init; }

    /// <summary>Only meaningful when <see cref="IsSuspension"/> is true.</summary>
    public SuspensionType Type { get; init; }

    /// <summary>The Manila calendar day the suspension covers.</summary>
    public DateOnly EffectiveDay { get; init; }

    /// <summary>Start of <see cref="EffectiveDay"/> in UTC.</summary>
    public DateTime StartsAtUtc { get; init; }

    /// <summary>End of <see cref="EffectiveDay"/> in UTC.</summary>
    public DateTime EndsAtUtc { get; init; }

    /// <summary>Hex SHA-256 of the item link.</summary>
    public string ExternalId { get; init; } = string.Empty;

    /// <summary>Why the item was rejected; debugging aid only.</summary>
    public string? RejectionReason { get; init; }

    public static SuspensionClassification NotSuspension(string reason) =>
        new() { IsSuspension = false, RejectionReason = reason };
}