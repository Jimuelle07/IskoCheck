using System.Globalization;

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

    /// <summary>Days offices serve, shown before the service hours, e.g. "Tue–Sat".</summary>
    public string ServiceDays { get; set; } = DefaultServiceDays;

    public const string DefaultServiceDays = "Tue–Sat";

    /// <summary>Hours shown on window cards for offices without their own hours.</summary>
    public string DefaultOfficeHours =>
        $"{ServiceDays}, {ServiceHoursStart.ToString("h:mm tt", CultureInfo.InvariantCulture)}–{ServiceHoursEnd.ToString("h:mm tt", CultureInfo.InvariantCulture)}";
}