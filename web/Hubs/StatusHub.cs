using Microsoft.AspNetCore.SignalR;

namespace IskoCheck.Web.Hubs;

// Clients never invoke hub methods; this receive-only hub is anonymous on purpose.
public class StatusHub : Hub
{
    public const string WindowUpdated = "windowUpdated";
    public const string BoardChanged = "boardChanged";
    public const string SuspensionChanged = "suspensionChanged";
}
