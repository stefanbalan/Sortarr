using Microsoft.EntityFrameworkCore;
using Sortarr.Web.Data;

namespace Sortarr.Web.Providers;

/// <summary>
/// Provides methods to manage albums in the database.
/// </summary>
/// <param name="context">The database context</param>
public class AlbumProvider(SortarrContext context)
{
    /// <summary>
    /// Gets an existing album from the database or creates a new one if it doesn't exist.
    /// </summary>
    /// <param name="path">The relative path of the album</param>
    /// <param name="name">The name of the album</param>
    /// <returns>The existing or newly created album</returns>
    public async Task<Album> GetOrCreateAsync(string path, string name)
    {
        var album = await context.Albums.FirstOrDefaultAsync(a => a.Path == path);

        if (album is null)
        {
            album = new Album
            {
                Name = name,
                Path = path
            };
            context.Albums.Add(album);
            await context.SaveChangesAsync();
        }

        return album;
    }
}

