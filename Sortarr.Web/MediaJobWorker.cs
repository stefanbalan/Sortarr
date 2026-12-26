using Microsoft.EntityFrameworkCore;
using Sortarr.Web.Data;

namespace Sortarr.Web;

public sealed class MediaJobWorker(IServiceScopeFactory scopeFactory, ILogger<MediaJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverInterruptedJobsAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SortarrContext>();
            var job = await context.MediaJobs
                .Where(candidate => candidate.Status == MediaJob.Pending)
                .OrderBy(candidate => candidate.CreatedAt)
                .FirstOrDefaultAsync(stoppingToken);

            if (job is null)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                continue;
            }

            job.Status = MediaJob.Running;
            await context.SaveChangesAsync(stoppingToken);

            try
            {
                var scanner = scope.ServiceProvider.GetRequiredService<MediaFileScanner>();
                await scanner.IndexNewDirectoryAsync(new DirectoryInfo(job.SourcePath), job, stoppingToken);
                job.Status = MediaJob.Completed;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                job.Status = MediaJob.Failed;
                job.Error = exception.Message;
                logger.LogError(exception, "Media import job {JobId} failed", job.Id);
            }

            job.FinishedAt = DateTime.UtcNow;
            await context.SaveChangesAsync(stoppingToken);
        }
    }

    private async Task RecoverInterruptedJobsAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SortarrContext>();
        var interruptedJobs = await context.MediaJobs
            .Where(job => job.Status == MediaJob.Running)
            .ToListAsync(cancellationToken);

        foreach (var job in interruptedJobs)
        {
            job.Status = MediaJob.Pending;
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
