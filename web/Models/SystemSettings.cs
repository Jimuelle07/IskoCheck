namespace IskoCheck.Web.Models;

/// <summary>
/// Singleton: the table always holds exactly one row, with Id = 1.
/// Deliberately has no navigation property and is unconnected to Suspension.
/// Defaults are recorded here for DbSeeder (M1-05) and are not hard-coded:
/// StalenessThresholdMinutes = 240 (admin range 30-720),
/// ServiceHoursStart = 08:00, ServiceHoursEnd = 17:00.
/// </summary>
public class SystemSettings
{
    /// <summary>Always 1.</summary>
    public int Id { get; set; }

    public int StalenessThresholdMinutes { get; set; }
    public TimeOnly ServiceHoursStart { get; set; }
    public TimeOnly ServiceHoursEnd { get; set; }
}