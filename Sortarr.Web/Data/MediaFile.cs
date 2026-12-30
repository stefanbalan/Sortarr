using FastHashes;
using Sortarr.Web.Providers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sortarr.Web.Data;

public sealed class MediaFile : IEquatable<MediaFile>
{
    public int Id { get; set; }
    public int AlbumId { get; set; }
    public required Album Album { get; set; }
    public required string Name { get; set; }
    public long Size { get; set; }
    public DateTime CreationTime { get; set; }
    public required string Hash { get; set; }
    public bool Deleted { get; set; }
    public string? SourcePath { get; set; }
    public string History { get; set; } = "[]";

    public bool Equals(MediaFile? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Hash == other.Hash;
    }

    public override bool Equals(object? obj)
        => Equals(obj as MediaFile);

    public override int GetHashCode()
        => Hash != null ? Hash.GetHashCode() : 0;

    public void AddHistory(string status, string? previousName = null)
    {
        var history = JsonSerializer.Deserialize<List<MediaFileChange>>(History) ?? [];
        history.Add(new MediaFileChange(status, DateTime.UtcNow, previousName));
        History = JsonSerializer.Serialize(history.TakeLast(5));
    }

    public static bool operator ==(MediaFile left, MediaFile right)
        => Equals(left, right);

    public static bool operator !=(MediaFile? left, MediaFile right)
        => !Equals(left, right);


    public static async ValueTask<MediaFile> FromFileAsync(FileInfo fileInfo, Album album, string? fileHash = null)
    {
        var hashString = fileHash ?? await MetadataProvider.GetFileHashAsync(fileInfo);
        return new MediaFile
        {
            Name = fileInfo.Name,
            Size = fileInfo.Length,
            CreationTime = fileInfo.CreationTime,
            Hash = hashString,
            AlbumId = album.Id,
            Album = album
        };
    }
}

public record MediaFileChange(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("date")] DateTime Date,
    [property: JsonPropertyName("previousName")] string? PreviousName = null);