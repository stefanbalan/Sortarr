namespace Sortarr.Web;

public sealed class MediaJobExecutionControl
{
    private readonly object gate = new();
    private readonly Dictionary<int, CancellationTokenSource> activeJobs = [];

    public CancellationTokenSource Register(int jobId, CancellationToken stoppingToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        lock (gate)
        {
            if (!activeJobs.TryAdd(jobId, source))
            {
                source.Dispose();
                throw new InvalidOperationException($"Media job {jobId} is already running.");
            }
        }

        return source;
    }

    public void Pause(int jobId)
    {
        lock (gate)
        {
            if (activeJobs.TryGetValue(jobId, out var source))
                source.Cancel();
        }
    }

    public void Unregister(int jobId, CancellationTokenSource source)
    {
        lock (gate)
        {
            if (activeJobs.TryGetValue(jobId, out var registeredSource) && registeredSource == source)
            {
                activeJobs.Remove(jobId);
                source.Dispose();
            }
        }
    }
}
