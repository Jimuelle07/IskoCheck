namespace IskoCheck.Web.Services;

public sealed record TeamMember(string Name, string Role, string LinkedIn, string GitHub, string Photo);

// Shown on the privacy page and described in its structured data.
public static class ProjectTeam
{
    public static readonly IReadOnlyList<TeamMember> Members =
    [
        new("Jimuelle Patron", "Project Lead and QA Engineer", "https://www.linkedin.com/in/jimuelle-patron-686454385/", "Jimuelle07", "jimuelle"),
        new("Samantha Nicole Angeles", "Board Manager and Software Developer", "https://www.linkedin.com/in/samantha-nicole-angeles-8b805a38a/", "SamNDAngeles", "samantha"),
        new("Yancy Allen Tiburcio", "Data and Software Developer", "https://www.linkedin.com/in/yancy-allen-tiburcio-754155404/", "yncyyalln", "yancy"),
        new("Tyrone Louis Teemer", "Software Developer and Quality Assurance", "https://www.linkedin.com/in/tyrone-louis-teemer-809383421/", "DiceTL", "tyrone")
    ];
}
