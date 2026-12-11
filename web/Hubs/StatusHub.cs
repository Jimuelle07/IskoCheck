using Microsoft.AspNetCore.SignalR;

namespace IskoCheck.Web.Hubs;

// Server-to-client only (D3): clients never invoke hub methods. Anonymous on purpose.
public class StatusHub : Hub
{
    public const string WindowUpdated = "windowUpdated";
    public const string BoardChanged = "boardChanged";
    public const string SuspensionChanged = "suspensionChanged";
}
