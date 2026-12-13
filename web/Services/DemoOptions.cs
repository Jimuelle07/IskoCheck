namespace IskoCheck.Web.Services;

public class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; set; }

    // While demo rows exist, re-randomize this often so they never go stale (posts are at most 90 minutes old,
    // so 120 keeps them inside the default 240-minute staleness threshold).
    public int RefreshMinutes { get; set; } = 120;
}
