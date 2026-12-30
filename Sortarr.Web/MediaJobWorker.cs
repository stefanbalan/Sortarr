using Microsoft.EntityFrameworkCore;
using Sortarr.Web.Data;

namespace Sortarr.Web;

public sealed class MediaJobWorker(
    IServiceScopeFactory scopeFactory,
    MediaJobExecutionControl executionControl,
    ILogger<MediaJobWorker> logger) : BackgroundService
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

            var jobCancellation = executionControl.Register(job.Id, stoppingToken);
            try
            {
                job.Status = MediaJob.Running;
                await context.SaveChangesAsync(stoppingToken);

                var scanner = scope.ServiceProvider.GetRequiredService<MediaFileScanner>();
                if (job.IsLibraryScan)
                    await scanner.ScanAndCompareAsync(job, jobCancellation.Token);
                else
                    await scanner.IndexNewDirectoryAsync(new DirectoryInfo(job.SourcePath), job, jobCancellation.Token);
                await context.MediaJobs
                    .Where(candidate => candidate.Id == job.Id && candidate.Status == MediaJob.Running)
                    .ExecuteUpdateAsync(updates => updates
                        .SetProperty(candidate => candidate.Status, MediaJob.Completed)
                        .SetProperty(candidate => candidate.FinishedAt, DateTime.UtcNow), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (jobCancellation.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                await context.MediaJobs
                    .Where(candidate => candidate.Id == job.Id && candidate.Status == MediaJob.Running)
                    .ExecuteUpdateAsync(updates => updates
                        .SetProperty(candidate => candidate.Status, MediaJob.Failed)
                        .SetProperty(candidate => candidate.Error, exception.Message)
                        .SetProperty(candidate => candidate.FinishedAt, DateTime.UtcNow), stoppingToken);
                logger.LogError(exception, "Media import job {JobId} failed", job.Id);
            }
            finally
            {
                executionControl.Unregister(job.Id, jobCancellation);
            }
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
