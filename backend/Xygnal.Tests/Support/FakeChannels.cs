using Jagveer.Platform.Runtime.Channels;

namespace Xygnal.Tests;

/// <summary>A workspace's channel that wants to hear about everything.</summary>
internal sealed class FakeChannels : IChannels
{
    public List<ChannelMessage> Posts { get; } = [];

    public Task PostAsync(Guid ownerId, ChannelMessage message, CancellationToken ct)
    {
        Posts.Add(message);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid ownerId, CancellationToken ct) => Task.CompletedTask;
}
