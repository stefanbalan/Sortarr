namespace Sortarr.Web.Data;

public class MediaJob
{
    public int Id { get; set; }
    public required string SourcePath { get; set; }
    public bool IsLibraryScan { get; set; }
    public string Status { get; set; } = Pending;
    public int FilesProcessed { get; set; }
    public int TotalFiles { get; set; }
    public int DuplicatesSkipped { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }

    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Paused = "Paused";
    public const string Cancelled = "Cancelled";
}
