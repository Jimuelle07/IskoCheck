using IskoCheck.Web.Hubs;
using Microsoft.AspNetCore.SignalR;

// Records Clients.All sends; the controller uses nothing else on the hub.
public sealed class RecordingHubContext : IHubContext<StatusHub>, IHubClients, IClientProxy
{
    public List<(string Method, object?[] Args)> Calls { get; } = new();

    IHubClients IHubContext<StatusHub>.Clients => this;
    IGroupManager IHubContext<StatusHub>.Groups => throw new NotSupportedException();
    public IClientProxy All => this;

    public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
    {
        lock (Calls) Calls.Add((method, args));
        return Task.CompletedTask;
    }

    public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
    public IClientProxy Client(string connectionId) => throw new NotSupportedException();
    public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
    public IClientProxy Group(string groupName) => throw new NotSupportedException();
    public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
    public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
    public IClientProxy User(string userId) => throw new NotSupportedException();
    public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
}
