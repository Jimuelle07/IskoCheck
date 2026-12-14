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

public enum UsageEventType
{
    BoardViewed,
    MapViewed,
    WindowViewed,
    DecisionReported
}

