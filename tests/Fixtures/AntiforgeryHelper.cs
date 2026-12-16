using System.Net;
using System.Text.RegularExpressions;

public static partial class AntiforgeryHelper
{
    public const string FieldName = "__RequestVerificationToken";

    public static string ExtractToken(string html, string page)
    {
        var match = TokenRegex().Match(html);
        Assert.That(match.Success, Is.True, $"No antiforgery token on {page}");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();
}
