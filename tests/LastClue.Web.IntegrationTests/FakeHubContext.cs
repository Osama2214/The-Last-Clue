using LastClue.Web.Realtime;
using Microsoft.AspNetCore.SignalR;

namespace LastClue.Web.IntegrationTests;

/// <summary>
/// Hand-rolled stand-in for <see cref="IHubContext{GameHub}"/> that records every send
/// instead of touching a real hub. Failures enqueued on <see cref="Failures"/> are thrown
/// by the next send, which lets tests simulate a crash mid-dispatch and a later recovery.
/// </summary>

public sealed class FakeHubContext : IHubContext<GameHub>
{
    public List<SentEvent> Sent { get; } = [];
    public Queue<Exception> Failures { get; } = [];
    public IHubClients Clients { get; }

    IGroupManager IHubContext<GameHub>.Groups => throw new NotImplementedException();

    public FakeHubContext() => Clients = new FakeHubClients(this);
}

public sealed record SentEvent(string Group, string Method, object?[] Arguments);

public sealed class FakeHubClients(FakeHubContext owner) : IHubClients
{
    public IClientProxy All => Proxy("all");
    public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => Proxy("all-except");
    public IClientProxy Client(string connectionId) => Proxy("client:" + connectionId);
    public IClientProxy Clients(IReadOnlyList<string> connectionIds) => Proxy("clients");
    public IClientProxy Group(string groupName) => Proxy("group:" + groupName);
    public IClientProxy Groups(IReadOnlyList<string> groupNames) => Proxy("groups");
    public IClientProxy OthersInGroup(string groupName, string connectionIdToExclude) =>
        Proxy("others-in-group:" + groupName);
    public IClientProxy User(string userId) => Proxy("user:" + userId);
    public IClientProxy Users(IReadOnlyList<string> userIds) => Proxy("users");

    IClientProxy IHubClients<IClientProxy>.GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds)
    {
        throw new NotImplementedException();
    }

    private IClientProxy Proxy(string group) => new FakeClientProxy(owner, group);
}

public sealed class FakeClientProxy(FakeHubContext owner, string group) : IClientProxy
{
    public Task SendCoreAsync(string method, object?[]? args, CancellationToken cancellationToken = default)
    {
        if (owner.Failures.TryDequeue(out var failure))
            throw failure;
        owner.Sent.Add(new SentEvent(group, method, args ?? []));
        return Task.CompletedTask;
    }
}
