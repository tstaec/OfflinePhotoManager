using System.Collections.Concurrent;
using System.Threading.Channels;

namespace OfflinePhotoManager.Api.Services;

public sealed class ReorganizationCopyQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _active = new();
    private readonly ConcurrentDictionary<Guid, byte> _cancelledBeforeStart = new();

    public ValueTask QueueAsync(Guid jobId, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(jobId, cancellationToken);

    public bool Cancel(Guid jobId)
    {
        if (_active.TryGetValue(jobId, out var cancellation))
        {
            cancellation.Cancel();
            return true;
        }

        _cancelledBeforeStart.TryAdd(jobId, 0);
        return true;
    }

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    public CancellationTokenSource Start(Guid jobId, CancellationToken stoppingToken)
    {
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        if (!_active.TryAdd(jobId, cancellation))
        {
            cancellation.Dispose();
            throw new InvalidOperationException("The reorganization copy job is already active.");
        }

        if (_cancelledBeforeStart.TryRemove(jobId, out _))
        {
            cancellation.Cancel();
        }

        return cancellation;
    }

    public void Complete(Guid jobId)
    {
        _active.TryRemove(jobId, out _);
    }
}
