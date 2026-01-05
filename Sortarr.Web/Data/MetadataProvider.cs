using FastHashes;

namespace Sortarr.Web.Data;

public class MetadataProvider
{
    public static async Task<string> GetFileHashAsync(FileInfo fileInfo)
    {
        const int hashLength = 131072; // 128 KB
        byte[] buffer = new byte[hashLength];
        int bytesRead = 0;
        await using (var stream = fileInfo.OpenRead())
        {
            bytesRead = await stream.ReadAsync(buffer, 0, hashLength);
        }

        var hasher = new MurmurHash64();
        var hashBytes = hasher.ComputeHash(buffer, 0, bytesRead);
        var hashString = BitConverter.ToString(hashBytes).Replace("-", string.Empty);
        return hashString;
    }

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
