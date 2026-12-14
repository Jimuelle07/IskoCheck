using System.Text.RegularExpressions;
using IskoCheck.Web.ViewModels;
using Microsoft.Extensions.Localization;

namespace IskoCheck.Web.ViewModels.Shared;

public static partial class StatusTextLocalizer
{
    public static string Localize(IStringLocalizer<SharedResource> localizer, string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        var age = AgePattern().Match(text);
        if (age.Success)
        {
            if (text == "just now") return localizer[text].Value;
            if (age.Groups["hours"].Success)
                return localizer["{h} h {m} min ago"].Value.Replace("{h}", age.Groups["hours"].Value).Replace("{m}", age.Groups["minutes"].Value);
            return localizer["{n} min ago"].Value.Replace("{n}", age.Groups["minutes"].Value);
        }
        var source = OfficeSourcePattern().Match(text);
        if (source.Success) return localizer["Official office · {0}"].Value.Replace("{0}", localizer[source.Groups["role"].Value].Value);
        var reports = ReportsTodayPattern().Match(text);
        if (reports.Success)
        {
            var key = reports.Groups["count"].Value == "1" ? "1 report today" : "{n} reports today";
            return localizer[key].Value.Replace("{n}", reports.Groups["count"].Value);
        }
        var posted = PostedPattern().Match(text);
        if (posted.Success) return localizer["Posted {time} today"].Value.Replace("{time}", posted.Groups["time"].Value);
        var days = DaysPattern().Match(text);
        if (days.Success) return localizer["{0} days ago"].Value.Replace("{0}", days.Groups["days"].Value);
        var last = LastPostPattern().Match(text);
        if (last.Success) return localizer["Last official post {age} ago"].Value.Replace("{age}", Localize(localizer, last.Groups["age"].Value));
        var opens = OpensPattern().Match(text);
        if (opens.Success)
        {
            var key = text.StartsWith("Opens at ", StringComparison.Ordinal)
                ? "Opens at {time}"
                : "Office updates usually start at {time}";
            return localizer[key].Value.Replace("{time}", opens.Groups["time"].Value);
        }
        return localizer[text].Value;
    }

    [GeneratedRegex("^(?:(?<hours>\\d+) h )?(?<minutes>\\d+) min ago$", RegexOptions.CultureInvariant)]
    private static partial Regex AgePattern();

    [GeneratedRegex("^Official office · (?<role>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex OfficeSourcePattern();

    [GeneratedRegex("^(?<count>\\d+) reports? today$", RegexOptions.CultureInvariant)]
    private static partial Regex ReportsTodayPattern();

    [GeneratedRegex("^Posted (?<time>.+) today$", RegexOptions.CultureInvariant)]
    private static partial Regex PostedPattern();

    [GeneratedRegex("^(?<days>\\d+) days ago$", RegexOptions.CultureInvariant)]
    private static partial Regex DaysPattern();

    [GeneratedRegex("^Last official post (?<age>.+) ago$", RegexOptions.CultureInvariant)]
    private static partial Regex LastPostPattern();

    [GeneratedRegex("^(?:Opens at |Office updates usually start at )(?<time>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex OpensPattern();
}
