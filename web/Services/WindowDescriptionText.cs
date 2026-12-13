namespace IskoCheck.Web.Services;

public static class WindowDescriptionText
{
    private static readonly string[] ContactLabels =
    [
        "Local", "Direct", "Trunk", "Tel", "Telephone", "Fax", "Phone", "Mobile"
    ];

    public static string? ForPublic(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;

        List<string> publicSegments = [];
        foreach (var sourceSegment in description.Split('·'))
        {
            var segment = sourceSegment.Trim();
            if (segment.Length == 0 || IsContactLine(segment)) continue;
            publicSegments.Add(segment);
        }

        return publicSegments.Count == 0 ? null : string.Join(" · ", publicSegments);
    }

    private static bool IsContactLine(string segment)
    {
        foreach (var label in ContactLabels)
        {
            if (segment.StartsWith(label, StringComparison.OrdinalIgnoreCase)
                && (segment.Length == label.Length || !char.IsLetterOrDigit(segment[label.Length])))
            {
                return true;
            }
        }

        foreach (var character in segment)
        {
            if (!char.IsDigit(character) && character is not (' ' or '(' or ')' or '+' or '-' or ',' or '/'))
            {
                return false;
            }
        }

        return true;
    }
}
