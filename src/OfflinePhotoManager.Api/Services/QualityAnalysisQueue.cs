using System.Collections.Concurrent;
using System.Threading.Channels;

namespace OfflinePhotoManager.Api.Services;

public sealed class QualityAnalysisQueue
{
    private readonly Channel<Guid> channel = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> active = new();
    private readonly ConcurrentDictionary<Guid, byte> cancelledBeforeStart = new();

    public ValueTask QueueAsync(Guid jobId, CancellationToken cancellationToken) =>
        channel.Writer.WriteAsync(jobId, cancellationToken);

    public bool Cancel(Guid jobId)
    {
        if (active.TryGetValue(jobId, out var cancellation))
        {
            cancellation.Cancel();
            return true;
        }

        cancelledBeforeStart.TryAdd(jobId, 0);
        return true;
    }

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken cancellationToken) =>
        channel.Reader.ReadAllAsync(cancellationToken);

    public CancellationTokenSource Start(Guid jobId, CancellationToken stoppingToken)
    {
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        if (!active.TryAdd(jobId, cancellation))
        {
            cancellation.Dispose();
            throw new InvalidOperationException("The quality analysis job is already active.");
        }

        if (cancelledBeforeStart.TryRemove(jobId, out _))
        {
            cancellation.Cancel();
        }

        return cancellation;
    }

    public void Complete(Guid jobId)
    {
        active.TryRemove(jobId, out _);
    }
}
