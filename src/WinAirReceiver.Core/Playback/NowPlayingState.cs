// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Playback;

public sealed record NowPlayingState(
    DateTimeOffset UpdatedAt,
    string? Title,
    string? Artist,
    string? Album,
    string? Genre,
    string? Composer,
    NowPlayingProgress? Progress,
    NowPlayingVolume? Volume,
    string? ArtworkMimeType,
    byte[]? ArtworkBytes)
{
    public static NowPlayingState Empty { get; } = new(
        DateTimeOffset.MinValue,
        Title: null,
        Artist: null,
        Album: null,
        Genre: null,
        Composer: null,
        Progress: null,
        Volume: null,
        ArtworkMimeType: null,
        ArtworkBytes: null);

    public int ArtworkByteCount => ArtworkBytes?.Length ?? 0;

    public NowPlayingState WithMetadata(NowPlayingMetadata metadata, DateTimeOffset updatedAt)
    {
        return this with
        {
            UpdatedAt = updatedAt,
            Title = Choose(metadata.Title, Title),
            Artist = Choose(metadata.Artist, Artist),
            Album = Choose(metadata.Album, Album),
            Genre = Choose(metadata.Genre, Genre),
            Composer = Choose(metadata.Composer, Composer)
        };
    }

    public NowPlayingState WithProgress(NowPlayingProgress progress, DateTimeOffset updatedAt)
    {
        return this with
        {
            UpdatedAt = updatedAt,
            Progress = progress
        };
    }

    public NowPlayingState WithVolume(NowPlayingVolume volume, DateTimeOffset updatedAt)
    {
        return this with
        {
            UpdatedAt = updatedAt,
            Volume = volume
        };
    }

    public NowPlayingState WithArtwork(string mimeType, byte[] bytes, DateTimeOffset updatedAt)
    {
        return this with
        {
            UpdatedAt = updatedAt,
            ArtworkMimeType = mimeType,
            ArtworkBytes = bytes.ToArray()
        };
    }

    public NowPlayingState Snapshot()
    {
        return this with
        {
            ArtworkBytes = ArtworkBytes?.ToArray()
        };
    }

    private static string? Choose(string? incoming, string? existing)
    {
        return string.IsNullOrWhiteSpace(incoming) ? existing : incoming;
    }
}
