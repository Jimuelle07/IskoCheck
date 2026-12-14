namespace IskoCheck.Web.Models;

public enum OfficeKind
{
    Registrar,
    Cashier,
    Other
}

public enum WindowState
{
    Open,
    Limited,
    Closed
}

public enum QueueLevel
{
    Short,
    Moderate,
    Long,
    NotMoving
}

public enum SuspensionSource
{
    Pup,
    DepEd,
    Malacanang
}

public static class SuspensionSourceNames
{
    /// <summary>The issuer as people write it ("PUP", "Malacañang"), not the enum identifier.</summary>
    public static string Display(SuspensionSource source) => source switch
    {
        SuspensionSource.Pup => "PUP",
        SuspensionSource.DepEd => "DepEd",
        SuspensionSource.Malacanang => "Malacañang",
        _ => source.ToString()
    };
}

public enum SuspensionType
{
    Classes,
    Work,
    ClassesAndWork
}

public enum SuspensionOrigin
{
    AutoIngested,
    ManualEntry
}

public static class SuspensionTypeNames
{
    public static string Display(SuspensionType type) => type switch
    {
        SuspensionType.Classes => "Classes",
        SuspensionType.Work => "Work",
        SuspensionType.ClassesAndWork => "Classes and work",
        _ => type.ToString()
    };
}

public static class SuspensionOriginNames
{
    public static string Display(SuspensionOrigin origin) => origin switch
    {
        SuspensionOrigin.AutoIngested => "Auto-ingested",
        SuspensionOrigin.ManualEntry => "Manual",
        _ => origin.ToString()
    };
}

public enum UsageEventType
{
    BoardViewed,
    MapViewed,
    WindowViewed,
    DecisionReported
}

