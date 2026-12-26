using Microsoft.EntityFrameworkCore;

namespace Sortarr.Web.Data;

public class SortarrContext(DbContextOptions<SortarrContext> options) : DbContext(options)
{
    // public static readonly LoggerFactory ConsoleLoggerFactory
    //     = new LoggerFactory(
    //         new []{ new ConsoleLoggerProvider()}
    //);

    //EXPLAIN QUERY PLAN SELECT* FROM 'Files' where length = 387850

    public DbSet<Album> Albums { get; set; }
    public DbSet<MediaFile> Files { get; set; }
    public DbSet<ActionLog> ActionLogs { get; set; }
    public DbSet<MediaJob> MediaJobs { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // MediaFile
        modelBuilder.Entity<MediaFile>()
            .ToTable("MediaFiles")
            .HasKey(mf => mf.Id);

        modelBuilder.Entity<MediaFile>().HasIndex(f => f.AlbumId);

        modelBuilder.Entity<MediaFile>().HasIndex(f => f.Name);
        modelBuilder.Entity<MediaFile>().Property(f => f.Name).HasMaxLength(255);

        modelBuilder.Entity<MediaFile>().HasIndex(f => f.Size);
        modelBuilder.Entity<MediaFile>().HasIndex(f => f.Hash);
        
        modelBuilder.Entity<MediaFile>().Property(f => f.SourcePath).HasMaxLength(512);

        modelBuilder.Entity<MediaJob>()
            .ToTable("MediaJobs")
            .HasKey(job => job.Id);
        modelBuilder.Entity<MediaJob>().HasIndex(job => job.Status);

        // Album
        modelBuilder.Entity<Album>()
            .ToTable("Albums")
            .HasKey(a => a.Id);
        modelBuilder.Entity<Album>().HasIndex(dir => dir.Path);

        // ActionLog

        base.OnModelCreating(modelBuilder);
    }

    // protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    // {
    //     var builder = new SqliteConnectionStringBuilder { DataSource = "data/index.db" };
    //
    //     optionsBuilder.UseSqlite(builder.ConnectionString);
    //     // optionsBuilder.UseLoggerFactory(ConsoleLoggerFactory);
    //
    //     base.OnConfiguring(optionsBuilder);
    // }
}

public record ActionLog(string ActionType)
{
    public int Id { get; set; }
    public DateTime Timestamp { get; set; }
    public string? Description { get; set; }
    public int? MediaFileId { get; set; }
    public MediaFile MediaFile { get; set; }
}

public class ActionType
{
    public const string FileAdded = "a";
    public const string FileMoved = "m";
    public const string FileMissing = "s";
    public const string FileDeleted = "d";
}