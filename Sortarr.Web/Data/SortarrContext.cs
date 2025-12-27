using Microsoft.EntityFrameworkCore;

//using Microsoft.Extensions.Logging.Debug;

namespace Sortarr.Web.Data;

public class SortarrContext(DbContextOptions<SortarrContext> options) : DbContext(options)
{
    // public static readonly LoggerFactory ConsoleLoggerFactory
    //     = new LoggerFactory(
    //         new []{ new ConsoleLoggerProvider()}
    //         );

    //EXPLAIN QUERY PLAN SELECT* FROM 'Files' where length = 387850

    public DbSet<Album> Albums { get; set; }
    public DbSet<MediaFile> Files { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MediaFile>()
            .ToTable("MediaFiles")
            .HasKey(mf => mf.Id);
            
        modelBuilder.Entity<MediaFile>().HasIndex(f => f.AlbumId);

        modelBuilder.Entity<MediaFile>().HasIndex(f => f.Name);
        modelBuilder.Entity<MediaFile>().Property(f => f.Name).HasMaxLength(255);

        modelBuilder.Entity<MediaFile>().HasIndex(f => f.Size);
        modelBuilder.Entity<MediaFile>().HasIndex(f => f.Hash);
   
            
        modelBuilder.Entity<Album>()
            .ToTable("Albums")
            .HasKey(a => a.Id);
        modelBuilder.Entity<Album>().HasIndex(dir => dir.Path);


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
public class Album
{
    public int Id { get; set; }
    /// <summary>
    /// Path on disk
    /// </summary>
    public string Path { get; set; }

    /// <summary>
    /// Created by the user, not automatically created
    /// </summary>
    public bool UserCreated { get; set; }

    public string Name { get; set; }

    public string? Description { get; set; }
}

public class MediaFile
{
    public int Id { get; set; }
    public int AlbumId { get; set; }
    public Album Album { get; set; }
    public string Name { get; set; }
    public long Size { get; set; }
    public DateTime CreationTime { get; set; }
    public string Hash { get; set; }
}