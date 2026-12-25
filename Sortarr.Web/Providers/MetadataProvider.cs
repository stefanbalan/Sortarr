using FastHashes;
using Sortarr.Web.Data;

namespace Sortarr.Web.Providers;

public class MetadataProvider
{
    /// <summary>
    /// Gets the hash of a file asynchronously.
    /// </summary>
    /// <param name="fileInfo">The file info for which to compute the hash.</param>
    /// <returns>The hash of the file.</returns>
    public static async Task<string> GetFileHashAsync(FileInfo fileInfo)
    {
        const int hashLength = 131072; // 128 KB
        byte[] buffer = new byte[hashLength];
        int bytesRead;
        await using (var stream = fileInfo.OpenRead())
        {
            bytesRead = await stream.ReadAsync(buffer, 0, hashLength);
        }

        var hasher = new MurmurHash128();
        var hashBytes = hasher.ComputeHash(buffer, 0, bytesRead);
        var hashString = BitConverter.ToString(hashBytes).Replace("-", string.Empty);
        return hashString;
    }

    /// <summary>
    /// Gets the auto destination album for a given creation date.
    /// </summary>
    /// <param name="creationDate">The creation date for which to find the auto destination album.</param>
    /// <param name="context">The database context.</param>
    /// <returns>The auto destination album.</returns>
    public static Album GetAutoDestinationAlbum(DateTime creationDate, SortarrContext context)
    {
        var path = $"{creationDate:yyyy/MM}";
        var album = context.Albums.FirstOrDefault(a => a.Path == path);
        if (album != null)
            return album;
        var autoDestinationAlbum = new Album
        {
            Name = creationDate.ToString("yyyy-MM"),
            Path = path,
            UserCreated = false,
            Description = $"Auto-generated album for {creationDate:yyyy-MM}"
        };
        context.Albums.Add(autoDestinationAlbum);
        return autoDestinationAlbum;
    }
}
