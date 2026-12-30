using Microsoft.EntityFrameworkCore;
using Sortarr.Web.Providers;
using FileSystemLinks;
using System.ComponentModel;

namespace Sortarr.Web.Data;

public class MediaFileScanner(SortarrContext context, IConfiguration configuration)
{
    private readonly string _mediaPath = configuration["Media:Path"] ?? "media";

    public async Task ScanAndCompareAsync(MediaJob? job = null, CancellationToken cancellationToken = default)
    {
        var mediaDirectory = new DirectoryInfo(_mediaPath);
        if (!mediaDirectory.Exists)
        {
            if (job is not null)
                throw new DirectoryNotFoundException($"Media directory does not exist: {mediaDirectory.FullName}");
            return;
        }

        var directoriesOnDisk = mediaDirectory.GetDirectories("*", SearchOption.AllDirectories)
            .Select(directory => (Directory: directory, Files: directory.EnumerateFiles().ToList()))
            .ToList();
        var unmatchedFiles = (await context.Files.Include(file => file.Album)
            .ToListAsync(cancellationToken)).ToList();

        if (job is not null)
        {
            job.TotalFiles = directoriesOnDisk.Sum(directory => directory.Files.Count);
            await context.SaveChangesAsync(cancellationToken);
        }

        foreach (var (directoryInfo, filesOnDisk) in directoriesOnDisk)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var albumPath = Path.GetRelativePath(mediaDirectory.FullName, directoryInfo.FullName);
            var album = await context.Albums.FirstOrDefaultAsync(a => a.Path == albumPath, cancellationToken);
            if (album is null)
            {
                album = new Album { Name = directoryInfo.Name, Path = albumPath };
                context.Albums.Add(album);
            }

            foreach (var fileInfo in filesOnDisk)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var existing = unmatchedFiles.FirstOrDefault(file =>
                    file.AlbumId == album.Id &&
                    file.Name == fileInfo.Name &&
                    file.Size == fileInfo.Length);

                if (existing is not null)
                {
                    unmatchedFiles.RemoveAll(file => ReferenceEquals(file, existing));
                    if (existing.Deleted)
                    {
                        existing.Deleted = false;
                        existing.AddHistory("added");
                    }
                }
                else
                {
                    var hash = await MetadataProvider.GetFileHashAsync(fileInfo);
                    existing = unmatchedFiles.FirstOrDefault(file =>
                        file.Size == fileInfo.Length &&
                        (!string.IsNullOrEmpty(file.Hash)
                            ? string.Equals(file.Hash, hash, StringComparison.OrdinalIgnoreCase)
                            : Math.Abs((file.CreationTime - fileInfo.CreationTime).TotalDays) <= 1));

                    if (existing is not null)
                    {
                        var previousName = existing.Name;
                        var previousAlbumPath = existing.Album.Path;
                        var moved = previousName != fileInfo.Name || existing.AlbumId != album.Id;
                        unmatchedFiles.RemoveAll(file => ReferenceEquals(file, existing));
                        existing.Name = fileInfo.Name;
                        existing.Size = fileInfo.Length;
                        existing.CreationTime = fileInfo.CreationTime;
                        existing.Hash = hash;
                        existing.Deleted = false;
                        existing.AlbumId = album.Id;
                        existing.Album = album;

                        if (moved)
                        {
                            existing.AddHistory("moved", previousName);
                            var description = $"previousName='{previousName}', newName='{fileInfo.Name}'";
                            if (previousAlbumPath != albumPath)
                                description += $", previousAlbum='{previousAlbumPath}', newAlbum='{albumPath}'";
                            context.ActionLogs.Add(new ActionLog(ActionType.FileMoved)
                            {
                                MediaFile = existing,
                                Description = description,
                                Timestamp = DateTime.UtcNow
                            });
                        }
                        else
                        {
                            existing.AddHistory("added");
                        }
                    }
                    else
                    {
                        var newMediaFile = await MediaFile.FromFileAsync(fileInfo, album, hash);
                        newMediaFile.AddHistory("added");
                        context.Files.Add(newMediaFile);
                        context.ActionLogs.Add(new ActionLog(ActionType.FileAdded)
                        {
                            MediaFile = newMediaFile,
                            Description = $"name='{newMediaFile.Name}', album='{album.Path}', size='{newMediaFile.Size}', hash='{newMediaFile.Hash}'",
                            Timestamp = DateTime.UtcNow
                        });
                    }
                }

                if (job is not null)
                    job.FilesProcessed++;
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        foreach (var file in unmatchedFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.Deleted)
                continue;

            file.Deleted = true;
            file.AddHistory("removed");
            context.ActionLogs.Add(new ActionLog(ActionType.FileMissing)
            {
                MediaFile = file,
                Description = $"name='{file.Name}', album='{file.Album.Path}'",
                Timestamp = DateTime.UtcNow
            });
        }

        await context.SaveChangesAsync(cancellationToken);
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
            mediaFile.AddHistory("added");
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