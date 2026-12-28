using Microsoft.EntityFrameworkCore;
using Sortarr.Web.Providers;
using FileSystemLinks;
using System.ComponentModel;

namespace Sortarr.Web.Data;

public class MediaFileScanner(SortarrContext context, IConfiguration configuration)
{
    private readonly string _mediaPath = configuration["Media:Path"] ?? "media";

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
        var filesOnDisk = directoryInfo.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
        List<FileInfo> possiblyNewFiles;
        List<MediaFile> filesInDb = new List<MediaFile>();


        var albumPath = Path.GetRelativePath(_mediaPath, directoryInfo.FullName);
        var album = await context.Albums.FirstOrDefaultAsync(a => a.Path == albumPath);

        if (album is null)
        {
            album = new Album
            {
                Name = directoryInfo.Name,
                Path = albumPath
            };
            context.Albums.Add(album);
            possiblyNewFiles = filesOnDisk;
        }
        else
        {
            // Get all files in the database
            filesInDb = await context.Files
                .Include(mediaFile => mediaFile.Album)
                .Where(f => f.AlbumId == album.Id).ToListAsync();

            // Add new files
            possiblyNewFiles = filesOnDisk.Where(fond =>
            {
                var inDb = filesInDb.FirstOrDefault(fdb => fdb.Name == fond.Name && fdb.Size == fond.Length);
                if (inDb is not null)
                {
                    filesInDb.Remove(inDb);
                    return false;
                }

                return true; // possibly new
            }).ToList();
        }

        foreach (var fileInfo in possiblyNewFiles)
        {
            // try to find if hash exists
            var hash = await MetadataProvider.GetFileHashAsync(fileInfo);
            // in same album
            var existing = filesInDb.FirstOrDefault(fdb => fdb.Hash == hash && fdb.Size == fileInfo.Length);

            // in all db
            if (existing is not null)
            {
                filesInDb.Remove(existing);
            }
            else
            {
                existing = await context.Files.Include(mediaFile => mediaFile.Album).FirstOrDefaultAsync(fdb => fdb.Hash == hash && fdb.Size == fileInfo.Length);
            }

            if (existing is not null)
            {
                // found by hash, so moved/renamed file
                string changed = string.Empty;

                if (existing.Name != fileInfo.Name)
                {
                    changed = $"previousName='{existing.Name}', newName='{fileInfo.Name}'";
                    existing.Name = fileInfo.Name;
                }

                if (existing.Album.Name != albumPath)
                {
                    changed = string.IsNullOrEmpty(changed) ? string.Empty : $"{changed}, " + $"previousAlbum='{existing.Album.Name}', newAlbum='{albumPath}'";
                    existing.AlbumId = album.Id;
                    existing.Album = album;
                }

                context.ActionLogs.Add(new ActionLog(ActionType.FileMoved)
                {
                    MediaFileId = existing.Id,
                    ActionType = ActionType.FileMoved,
                    Description = changed,
                    Timestamp = DateTime.Now
                });
            }
            else
            {
                // not found by hash, truly a new file
                var newMediaFile = await MediaFile.FromFileAsync(fileInfo, album, hash);
                context.Files.Add(newMediaFile);
                context.ActionLogs.Add(new ActionLog(ActionType.FileAdded)
                {
                    MediaFile = newMediaFile,
                    // MediaFileId = newMediaFile.Id,
                    Description = $"name='{newMediaFile.Name}', album='{album.Path}', size='{newMediaFile.Size}', hash='{newMediaFile.Hash}'",
                    Timestamp = DateTime.Now
                });
            }
        }

        // Remove missing files
        foreach (var file in filesInDb)
        {
            var filePathOnDisk = Path.Combine(directoryInfo.FullName, file.Name);
            if (!File.Exists(filePathOnDisk))
            {
                file.Deleted = true;
                context.ActionLogs.Add(new ActionLog(ActionType.FileMissing)
                {
                    MediaFileId = file.Id,
                    Description = $"name='{file.Name}', album='{album.Path}'",
                    Timestamp = DateTime.Now
                });
                context.Files.Update(file);
            }
        }

        await context.SaveChangesAsync();
    }

    public async Task IndexNewDirectoryAsync(
        DirectoryInfo dirInfo,
        MediaJob job,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!dirInfo.Exists)
            throw new DirectoryNotFoundException($"Source directory does not exist: {dirInfo.FullName}");

        // Use the topmost directory name as album name
        var albumName = dirInfo.Name;
        var albumPath = albumName; // relative to /media
        var mediaRoot = _mediaPath;
        var useHardLinks = AreLikelyOnSameVolume(dirInfo.FullName, mediaRoot);
        var album = await context.Albums.FirstOrDefaultAsync(a => a.Path == albumPath);
        if (album == null)
        {
            album = new Album { Name = albumName, Path = albumPath };
            context.Albums.Add(album);
            await context.SaveChangesAsync(cancellationToken);
        }

        // Recursively enumerate all files
        var files = dirInfo.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
        job.TotalFiles = files.Count;
        await context.SaveChangesAsync(cancellationToken);

        foreach (var fileInfo in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Compute hash using MetadataProvider
            var hash = await MetadataProvider.GetFileHashAsync(fileInfo);
            var existing = await context.Files.Include(f => f.Album).FirstOrDefaultAsync(f => f.Hash == hash && f.Size == fileInfo.Length);
            if (existing != null)
            {
                job.DuplicatesSkipped++;
                job.FilesProcessed++;
                await context.SaveChangesAsync(cancellationToken);
                continue;
            }

            // Move file to /media/{albumName}/
            var destDir = Path.Combine(mediaRoot, albumName);
            if (!Directory.Exists(destDir))
                Directory.CreateDirectory(destDir);
            var destPath = GetUniqueDestinationPath(destDir, fileInfo.Name);

            var fullDestinationPath = Path.GetFullPath(destPath);
            var fullSourcePath = Path.GetFullPath(fileInfo.FullName);
            var pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (!fullDestinationPath.Equals(fullSourcePath, pathComparison))
            {
                if (useHardLinks)
                {
                    try
                    {
                        FileSystemLink.CreateHardLink(fullDestinationPath, fullSourcePath);
                    }
                    catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or Win32Exception)
                    {
                        File.Copy(fullSourcePath, fullDestinationPath);
                    }
                }
                else
                {
                    File.Copy(fullSourcePath, fullDestinationPath);
                }
            }

            // Create MediaFile and set SourcePath
            var mediaFile = await MediaFile.FromFileAsync(new FileInfo(destPath), album, hash);
            mediaFile.SourcePath = fileInfo.FullName;
            context.Files.Add(mediaFile);
            job.FilesProcessed++;
            await context.SaveChangesAsync(cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static bool AreLikelyOnSameVolume(string sourcePath, string destinationPath)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);

        if (OperatingSystem.IsWindows())
        {
            return string.Equals(
                Path.GetPathRoot(fullSourcePath),
                Path.GetPathRoot(fullDestinationPath),
                StringComparison.OrdinalIgnoreCase);
        }

        // shortcut: separate mounts of the same filesystem use copies, upgrade to device-ID comparison if that overhead matters.
        var sourceMount = GetMountPoint(fullSourcePath);
        var destinationMount = GetMountPoint(fullDestinationPath);
        return sourceMount is not null && string.Equals(sourceMount, destinationMount, StringComparison.Ordinal);
    }

    private static string? GetMountPoint(string path)
    {
        return DriveInfo.GetDrives()
            .Select(drive => Path.GetFullPath(drive.Name))
            .Where(root =>
            {
                var relativePath = Path.GetRelativePath(root, path);
                return relativePath == "." ||
                       (!Path.IsPathRooted(relativePath) &&
                        relativePath != ".." &&
                        !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
            })
            .OrderByDescending(root => root.Length)
            .FirstOrDefault();
    }

    private static string GetUniqueDestinationPath(string directory, string fileName)
    {
        var destination = Path.Combine(directory, fileName);
        if (!File.Exists(destination))
            return destination;

        var name = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var suffix = 1;
        do
        {
            destination = Path.Combine(directory, $"{name} ({suffix++}){extension}");
        } while (File.Exists(destination));

        return destination;
    }
}