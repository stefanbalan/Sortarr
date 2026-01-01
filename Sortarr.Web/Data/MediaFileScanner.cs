using Microsoft.EntityFrameworkCore;

namespace Sortarr.Web.Data;

public class MediaFileScanner
{
    private readonly SortarrContext _context;
    private readonly string _mediaPath;

    public MediaFileScanner(SortarrContext context, IConfiguration configuration)
    {
        _context = context;
        _mediaPath = configuration["Media:Path"] ?? "/media";
    }

    public async Task ScanAndCompareAsync()
    {
        // Get all files in the media directory (non-recursive, adjust as needed)
        var mediaDirectory = new DirectoryInfo(_mediaPath);
        if (!mediaDirectory.Exists)
            return;

        var directoriesOnDisk = mediaDirectory.GetDirectories("*", SearchOption.AllDirectories).ToList();

        foreach (var directoryInfo in directoriesOnDisk)
        {
            await RefreshDirectory(directoryInfo);
        }
    }

    private async Task RefreshDirectory(DirectoryInfo directoryInfo)
    {
        var albumPath = Path.GetRelativePath(_mediaPath, directoryInfo.FullName);
        var album = await _context.Albums.FirstOrDefaultAsync(a => a.Path == albumPath);

        if (album is null)
        {
            album = new Album
            {
                Name = directoryInfo.Name,
                Path = albumPath
            };
            _context.Albums.Add(album);
            await _context.SaveChangesAsync();
        }

        // Get all files in the database
        var filesInDb = await _context.Files.Where(f => f.AlbumId == album.Id).AsNoTracking().ToListAsync();
        var filesOnDisk = directoryInfo.EnumerateFiles("*", SearchOption.AllDirectories).ToList();

        // Add new files
        var possiblyNewFiles = filesOnDisk.Where(fond =>
        {
            var inDb = filesInDb.FirstOrDefault(fdb => fdb.Name == fond.Name && fdb.Size == fond.Length);
            if(inDb is not null)
            {
                filesInDb.Remove(inDb);
                return false;
            }
            return true; // possibly new
        }).ToList();

        foreach (var fileInfo in possiblyNewFiles)
        {
            var hash = await MediaFile.GetFileHashAsync(fileInfo);
            var existsInDb = await _context.Files.Include(mediaFile => mediaFile.Album).FirstOrDefaultAsync(fdb => fdb.Hash == hash && fdb.Size == fileInfo.Length);
            if (existsInDb is not null)
            {
                string changed = string.Empty;

                if (existsInDb.Name != fileInfo.Name)
                {
                    changed = $"previousName='{existsInDb.Name}', newName='{fileInfo.Name}'";
                    existsInDb.Name = fileInfo.Name;
                }

                if (existsInDb.Album.Name != albumPath)
                {
                    changed = string.IsNullOrEmpty(changed) ? string.Empty : $"{changed}, " + $"previousAlbum='{existsInDb.Album.Name}', newAlbum='{albumPath}'";
                    existsInDb.AlbumId = album.Id;
                    existsInDb.Album = album;
                }

                _context.ActionLogs.Add(new ActionLog(ActionType.FileMoved)
                {
                    MediaFileId = existsInDb.Id,
                    ActionType = ActionType.FileMoved,
                    Description = changed,
                    Timestamp = DateTime.Now
                });
            }
            else
            {
                // Truly new file
                var newMediaFile = await MediaFile.FromFileAsync(fileInfo, album, hash);
                _context.Files.Add(newMediaFile);
                await _context.SaveChangesAsync();
                _context.ActionLogs.Add(new ActionLog(ActionType.FileAdded)
                {
                    MediaFile = newMediaFile, 
                    // MediaFileId = newMediaFile.Id,
                    Description = $"name='{newMediaFile.Name}', album='{album.Path}', size='{newMediaFile.Size}', hash='{newMediaFile.Hash}'",
                    Timestamp = DateTime.Now
                });
            }
        }
        await _context.SaveChangesAsync();
        

        // Remove missing files
        foreach (var file in filesInDb)
        {
            var filePathOnDisk = Path.Combine(directoryInfo.FullName, file.Name);
            if (!File.Exists(filePathOnDisk))
            {
                file.Deleted = true;
                _context.ActionLogs.Add(new ActionLog(ActionType.FileMissing)
                {
                    MediaFileId = file.Id,
                    Description = $"name='{file.Name}', album='{album.Path}'",
                    Timestamp = DateTime.Now
                });
                _context.Files.Update(file);
            }
        }

        await _context.SaveChangesAsync();
    }
}