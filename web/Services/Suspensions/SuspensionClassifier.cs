namespace IskoCheck.Web.Services.Suspensions;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IskoCheck.Web.Models;

// Classifies feed items using configured keywords. It does no network or database work and never reads
// the clock; the effective day comes from the item text and publish instant.
public class SuspensionClassifier
{
    // Match whole words so "homework", "network", "classroom" and "classification" do not count.
    // "Government work" counts as a work term.
    private static readonly Regex WorkTerm = new(@"\bworks?\b", RegexOptions.CultureInvariant);
    private static readonly Regex ClassTerm = new(@"\bclass(?:es)?\b", RegexOptions.CultureInvariant);

    // Manila has a fixed UTC+8 offset.
    private static readonly TimeSpan ManilaOffset = TimeSpan.FromHours(8);

    private readonly SuspensionKeywords _keywords;

    public SuspensionClassifier(SuspensionKeywords keywords)
    {
        _keywords = keywords ?? throw new ArgumentNullException(nameof(keywords));
    }

    // Returns a rejection reason when required terms are missing, or the fields needed to create a suspension.
    public SuspensionClassification Classify(
        string itemText,
        string itemLink,
        DateTime publishedAtUtc,
        SuspensionSource sourceKind)
    {
        // Search only the title; the link is hashed but never searched.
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

    // Both class and work terms mean ClassesAndWork; work alone means Work; otherwise the type is Classes.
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

    // 00:00 Manila on this day as a UTC instant (16:00Z on the previous date).
    private static DateTime StartOfManilaDayUtc(DateOnly day) =>
        DateTime.SpecifyKind(
            day.ToDateTime(TimeOnly.MinValue).Subtract(ManilaOffset), DateTimeKind.Utc);

    // 00:00 Manila on the following day as a UTC instant; the end is exclusive.
    private static DateTime EndOfManilaDayUtc(DateOnly day) =>
        DateTime.SpecifyKind(
            day.AddDays(1).ToDateTime(TimeOnly.MinValue).Subtract(ManilaOffset), DateTimeKind.Utc);

    // The deduplication key is the lowercase hex SHA-256 of the item link.
    private static string ComputeExternalId(string itemLink)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(itemLink ?? string.Empty));
        return Convert.ToHexStringLower(bytes);
    }
}

public class SuspensionClassification
{
    public bool IsSuspension { get; init; }

    /// <summary>Only meaningful when <see cref="IsSuspension"/> is true.</summary>
    public SuspensionType Type { get; init; }

    /// <summary>The Manila calendar day the suspension covers.</summary>
    public DateOnly EffectiveDay { get; init; }
    public DateTime StartsAtUtc { get; init; }
    public DateTime EndsAtUtc { get; init; }
    /// <summary>Lowercase hex SHA-256 of the item link.</summary>
    public string ExternalId { get; init; } = string.Empty;

    /// <summary>Why the item was rejected; a debugging aid only.</summary>
    public string? RejectionReason { get; init; }

    public static SuspensionClassification NotSuspension(string reason) =>
        new() { IsSuspension = false, RejectionReason = reason };
}