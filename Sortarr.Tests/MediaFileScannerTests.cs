using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sortarr.Web.Data;
using System.Text.Json;
using Xunit;

namespace Sortarr.Tests;

public class MediaFileScannerTests
{
    [Fact]
    public async Task ScanAndCompareAsync_WhenMediaDirectoryDoesNotExist_DoesNothing()
    {
        await using var fixture = await ScannerFixture.CreateAsync();

        await fixture.ScanAsync();

        Assert.Empty(await fixture.Context.Albums.ToListAsync());
        Assert.Empty(await fixture.Context.Files.ToListAsync());
        Assert.Empty(await fixture.Context.ActionLogs.ToListAsync());
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenBackgroundScanMediaDirectoryDoesNotExist_Fails()
    {
        await using var fixture = await ScannerFixture.CreateAsync();

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            fixture.ScanAsync(new MediaJob { SourcePath = "media", IsLibraryScan = true }));
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenFileIsDiscovered_AddsAlbumFileAndLog()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        await fixture.WriteFileAsync("album", "track.bin", "track contents");

        await fixture.ScanAsync();

        var album = await fixture.Context.Albums.SingleAsync();
        var file = await fixture.Context.Files.SingleAsync();
        var actionLog = await fixture.Context.ActionLogs.SingleAsync();
        Assert.Equal("album", album.Name);
        Assert.Equal("album", album.Path);
        Assert.Equal("track.bin", file.Name);
        Assert.Equal(album.Id, file.AlbumId);
        Assert.Equal(ActionType.FileAdded, actionLog.ActionType);
        Assert.Equal(file.Id, actionLog.MediaFileId);
        var history = JsonSerializer.Deserialize<List<MediaFileChange>>(file.History);
        Assert.Equal("added", Assert.Single(history!).Status);
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenScannedAgain_DoesNotDuplicateFileOrLog()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        await fixture.WriteFileAsync("album", "track.bin", "track contents");

        await fixture.ScanAsync();
        await fixture.ScanAsync();

        Assert.Single(await fixture.Context.Albums.ToListAsync());
        Assert.Single(await fixture.Context.Files.ToListAsync());
        Assert.Single(await fixture.Context.ActionLogs.ToListAsync());
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenFileIsRenamed_UpdatesExistingFileAndLogsMove()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        var oldPath = await fixture.WriteFileAsync("album", "old.bin", "track contents");
        await fixture.ScanAsync();
        var originalFile = await fixture.Context.Files.SingleAsync();

        File.Move(oldPath, Path.Combine(Path.GetDirectoryName(oldPath)!, "new.bin"));
        await fixture.ScanAsync();

        var file = await fixture.Context.Files.SingleAsync();
        var actionLog = await fixture.Context.ActionLogs.OrderBy(log => log.Id).LastAsync();
        Assert.Equal(originalFile.Id, file.Id);
        Assert.Equal("new.bin", file.Name);
        Assert.Equal(ActionType.FileMoved, actionLog.ActionType);
        Assert.Equal(file.Id, actionLog.MediaFileId);
        Assert.Equal("previousName='old.bin', newName='new.bin'", actionLog.Description);
        var change = JsonSerializer.Deserialize<List<MediaFileChange>>(file.History)!.Last();
        Assert.Equal("moved", change.Status);
        Assert.Equal("old.bin", change.PreviousName);
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenFileMovesToAnotherAlbum_UpdatesAlbumAndHistory()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        var oldPath = await fixture.WriteFileAsync("old-album", "old.bin", "track contents");
        await fixture.ScanAsync();
        var originalFile = await fixture.Context.Files.SingleAsync();
        var newAlbumPath = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(oldPath)!)!, "new-album");
        Directory.CreateDirectory(newAlbumPath);

        File.Move(oldPath, Path.Combine(newAlbumPath, "new.bin"));
        await fixture.ScanAsync();

        var file = await fixture.Context.Files.SingleAsync();
        Assert.Equal(originalFile.Id, file.Id);
        Assert.Equal("new-album", file.Album.Path);
        var change = JsonSerializer.Deserialize<List<MediaFileChange>>(file.History)!.Last();
        Assert.Equal("moved", change.Status);
        Assert.Equal("old.bin", change.PreviousName);
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenFileIsMissing_MarksFileDeletedAndLogsMissingFile()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        var filePath = await fixture.WriteFileAsync("album", "track.bin", "track contents");
        await fixture.ScanAsync();
        var originalFile = await fixture.Context.Files.SingleAsync();

        File.Delete(filePath);
        await fixture.ScanAsync();

        var file = await fixture.Context.Files.SingleAsync();
        var actionLog = await fixture.Context.ActionLogs.OrderBy(log => log.Id).LastAsync();
        Assert.Equal(originalFile.Id, file.Id);
        Assert.True(file.Deleted);
        Assert.Equal(ActionType.FileMissing, actionLog.ActionType);
        Assert.Equal(file.Id, actionLog.MediaFileId);
        var change = JsonSerializer.Deserialize<List<MediaFileChange>>(file.History)!.Last();
        Assert.Equal("removed", change.Status);
        Assert.NotEqual(default, change.Date);
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenAlbumDirectoryIsMissing_MarksFilesDeleted()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        var filePath = await fixture.WriteFileAsync("album", "track.bin", "track contents");
        await fixture.ScanAsync();
        var originalFile = await fixture.Context.Files.SingleAsync();

        Directory.Delete(Path.GetDirectoryName(filePath)!, recursive: true);
        await fixture.ScanAsync();

        var file = await fixture.Context.Files.SingleAsync();
        Assert.Equal(originalFile.Id, file.Id);
        Assert.True(file.Deleted);
        Assert.Equal("removed", JsonSerializer.Deserialize<List<MediaFileChange>>(file.History)!.Last().Status);
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenHashIsMissing_MatchesSameSizeFileWithinOneDay()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        var oldPath = await fixture.WriteFileAsync("album", "old.bin", "track contents");
        await fixture.ScanAsync();
        var originalFile = await fixture.Context.Files.SingleAsync();
        originalFile.Hash = string.Empty;
        originalFile.CreationTime = File.GetCreationTime(oldPath).AddHours(23);
        await fixture.Context.SaveChangesAsync();

        File.Move(oldPath, Path.Combine(Path.GetDirectoryName(oldPath)!, "new.bin"));
        await fixture.ScanAsync();

        var file = await fixture.Context.Files.SingleAsync();
        Assert.Equal(originalFile.Id, file.Id);
        Assert.Equal("new.bin", file.Name);
        Assert.False(file.Deleted);
    }

    [Fact]
    public async Task ScanAndCompareAsync_WhenHashIsMissing_DoesNotMatchFileMoreThanOneDayApart()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        var oldPath = await fixture.WriteFileAsync("album", "old.bin", "track contents");
        await fixture.ScanAsync();
        var originalFile = await fixture.Context.Files.SingleAsync();
        originalFile.Hash = string.Empty;
        originalFile.CreationTime = File.GetCreationTime(oldPath).AddDays(-2);
        await fixture.Context.SaveChangesAsync();

        File.Move(oldPath, Path.Combine(Path.GetDirectoryName(oldPath)!, "new.bin"));
        await fixture.ScanAsync();

        var files = await fixture.Context.Files.OrderBy(file => file.Id).ToListAsync();
        Assert.Equal(2, files.Count);
        Assert.True(files[0].Deleted);
        Assert.Equal("new.bin", files[1].Name);
    }

    [Fact]
    public async Task MediaFile_AddHistory_KeepsOnlyTheLastFiveChanges()
    {
        await using var fixture = await ScannerFixture.CreateAsync();
        await fixture.WriteFileAsync("album", "track.bin", "track contents");
        await fixture.ScanAsync();
        var file = await fixture.Context.Files.SingleAsync();

        for (var index = 1; index <= 6; index++)
            file.AddHistory($"change-{index}");

        var history = JsonSerializer.Deserialize<List<MediaFileChange>>(file.History)!;
        Assert.Equal(5, history.Count);
        Assert.Equal("change-2", history[0].Status);
        Assert.Equal("change-6", history[^1].Status);
    }

    private sealed class ScannerFixture : IAsyncDisposable
    {
        private readonly string _rootDirectory;
        private readonly SqliteConnection _connection;
        private readonly MediaFileScanner _scanner;

        private ScannerFixture(string rootDirectory, SqliteConnection connection, SortarrContext context, MediaFileScanner scanner)
        {
            _rootDirectory = rootDirectory;
            _connection = connection;
            Context = context;
            _scanner = scanner;
        }

        public SortarrContext Context { get; }

        public static async Task<ScannerFixture> CreateAsync()
        {
            var rootDirectory = Path.Combine(Path.GetTempPath(), "Sortarr.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rootDirectory);
            var mediaPath = Path.Combine(rootDirectory, "media");

            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<SortarrContext>()
                .UseSqlite(connection)
                .Options;
            var context = new SortarrContext(options);
            await context.Database.MigrateAsync();
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Media:Path"] = mediaPath })
                .Build();

            return new ScannerFixture(rootDirectory, connection, context, new MediaFileScanner(context, configuration));
        }

        public async Task<string> WriteFileAsync(string albumName, string fileName, string contents)
        {
            var albumPath = Path.Combine(_rootDirectory, "media", albumName);
            Directory.CreateDirectory(albumPath);
            var filePath = Path.Combine(albumPath, fileName);
            await File.WriteAllTextAsync(filePath, contents);
            return filePath;
        }

        public Task ScanAsync(MediaJob? job = null) => _scanner.ScanAndCompareAsync(job);

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await _connection.DisposeAsync();
            if (Directory.Exists(_rootDirectory))
                Directory.Delete(_rootDirectory, recursive: true);
        }
    }
}