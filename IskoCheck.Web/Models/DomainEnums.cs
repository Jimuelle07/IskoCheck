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

