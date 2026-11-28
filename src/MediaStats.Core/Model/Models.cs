using System;
using System.Collections.Generic;

namespace MediaStats.Core.Model
{
    /// <summary>Platform-neutral description of a media item, captured when played or scanned.</summary>
    public sealed class MediaItemInfo
    {
        public string Id { get; set; }

        /// <summary>Movie, Episode, Audio, MusicVideo, Video, TvChannel, AudioBook, ...</summary>
        public string Type { get; set; }

        public string Name { get; set; }

        public string SeriesId { get; set; }

        public string SeriesName { get; set; }

        public string SeasonId { get; set; }

        public int? SeasonNumber { get; set; }

        public int? EpisodeNumber { get; set; }

        public string Album { get; set; }

        public string AlbumId { get; set; }

        public string AlbumArtist { get; set; }

        public string[] Artists { get; set; }

        public int? ProductionYear { get; set; }

        public DateTime? PremiereDate { get; set; }

        public DateTime? DateAdded { get; set; }

        public long? RuntimeTicks { get; set; }

        public string LibraryId { get; set; }

        public string LibraryName { get; set; }

        public string OfficialRating { get; set; }

        public string[] Genres { get; set; }

        public string[] Actors { get; set; }

        public string[] Directors { get; set; }

        public string Container { get; set; }

        public string VideoCodec { get; set; }

        public string AudioCodec { get; set; }

        public int? Width { get; set; }

        public int? Height { get; set; }

        /// <summary>SDR, HDR10, HDR10+, HLG, DolbyVision ... as reported by the server.</summary>
        public string VideoRange { get; set; }

        public string AudioLanguage { get; set; }

        public long? Bitrate { get; set; }

        public long? SizeBytes { get; set; }

        /// <summary>Number of users the server reports as having played this item (library scans only).</summary>
        public int? PlayedUserCount { get; set; }
    }

    public enum PlaybackEventKind
    {
        Start,
        Progress,
        Stop,
    }

    public sealed class TranscodeDetails
    {
        public bool IsVideoDirect { get; set; }

        public bool IsAudioDirect { get; set; }

        public string VideoCodec { get; set; }

        public string AudioCodec { get; set; }

        public string Container { get; set; }

        public int? Width { get; set; }

        public int? Height { get; set; }

        public long? Bitrate { get; set; }

        public string HardwareAcceleration { get; set; }

        public string[] Reasons { get; set; }
    }

    /// <summary>A normalised playback event produced by a platform adapter.</summary>
    public sealed class PlaybackEvent
    {
        public PlaybackEventKind Kind { get; set; }

        public DateTime TimestampUtc { get; set; }

        public string ServerSessionId { get; set; }

        public string PlaySessionId { get; set; }

        public string UserId { get; set; }

        public string UserName { get; set; }

        public string ItemId { get; set; }

        public string ItemType { get; set; }

        public string ItemName { get; set; }

        public string LibraryId { get; set; }

        public long? RuntimeTicks { get; set; }

        /// <summary>Lazily resolves full item metadata. Invoked on the background worker, never on the event thread.</summary>
        public Func<MediaItemInfo> ResolveItem { get; set; }

        public long? PositionTicks { get; set; }

        public bool IsPaused { get; set; }

        public bool PlayedToCompletion { get; set; }

        public string Client { get; set; }

        public string AppVersion { get; set; }

        public string DeviceName { get; set; }

        public string DeviceId { get; set; }

        /// <summary>DirectPlay, DirectStream, Transcode or null when unknown.</summary>
        public string PlayMethod { get; set; }

        public TranscodeDetails Transcode { get; set; }

        /// <summary>Bitrate of the source media being played, when known.</summary>
        public long? SourceBitrate { get; set; }
    }

    public sealed class ServerUser
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public bool IsAdministrator { get; set; }

        public bool IsDisabled { get; set; }

        public DateTime? LastActivityUtc { get; set; }

        public bool HasImage { get; set; }

        public string ImageTag { get; set; }
    }

    public sealed class LibraryInfo
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public string CollectionType { get; set; }
    }

    /// <summary>A currently running playback session as reported live by the server.</summary>
    public sealed class LiveSession
    {
        public string SessionId { get; set; }

        public string UserId { get; set; }

        public string UserName { get; set; }

        public string Client { get; set; }

        public string AppVersion { get; set; }

        public string DeviceName { get; set; }

        public string DeviceType { get; set; }

        public DateTime? LastActivityUtc { get; set; }

        public string ItemId { get; set; }

        public string ItemName { get; set; }

        public string ItemType { get; set; }

        public string SeriesName { get; set; }

        public string SeriesId { get; set; }

        public int? SeasonNumber { get; set; }

        public int? EpisodeNumber { get; set; }

        public long? RuntimeTicks { get; set; }

        public long? PositionTicks { get; set; }

        public bool IsPaused { get; set; }

        public string PlayMethod { get; set; }

        public TranscodeDetails Transcode { get; set; }

        public string SourceVideoCodec { get; set; }

        public string SourceAudioCodec { get; set; }

        public int? SourceHeight { get; set; }

        public string SourceVideoRange { get; set; }

        /// <summary>When MediaStats started tracking this playback, if it is tracking it.</summary>
        public DateTime? TrackedSinceUtc { get; set; }
    }

    public sealed class ActivityKinds
    {
        public const string PlaybackStarted = "playback_started";
        public const string PlaybackCompleted = "playback_completed";
        public const string PlaybackStopped = "playback_stopped";
        public const string ItemAdded = "item_added";
        public const string UserActive = "user_active";

        public static readonly string[] All = { PlaybackStarted, PlaybackCompleted, PlaybackStopped, ItemAdded, UserActive };
    }

    public static class ItemTypes
    {
        public const string Movie = "Movie";
        public const string Episode = "Episode";
        public const string Series = "Series";
        public const string Season = "Season";
        public const string Audio = "Audio";
        public const string MusicAlbum = "MusicAlbum";
        public const string MusicArtist = "MusicArtist";
        public const string MusicVideo = "MusicVideo";

        public static readonly HashSet<string> Trackable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Movie, Episode, Audio, MusicVideo, "Video", "AudioBook", "TvChannel", "Recording", "Trailer",
        };
    }

    /// <summary>An episode the server knows about but has no file for (a "virtual" / missing episode).</summary>
    public sealed class MissingEpisodeInfo
    {
        public string Id { get; set; }

        public string SeriesId { get; set; }

        public string SeriesName { get; set; }

        public int? SeasonNumber { get; set; }

        public int? EpisodeNumber { get; set; }

        public string Name { get; set; }

        /// <summary>First air date as reported by the server's metadata, if known.</summary>
        public DateTime? PremiereDate { get; set; }
    }

    /// <summary>An owned movie and the TMDb ids the server's metadata assigned to it.</summary>
    public sealed class CollectionMovieInfo
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public int? ProductionYear { get; set; }

        public string LibraryId { get; set; }

        public string TmdbId { get; set; }

        public string ImdbId { get; set; }

        /// <summary>Set only when the server stores it (Jellyfin does; Emby 4.10 does not).</summary>
        public string TmdbCollectionId { get; set; }
    }

    /// <summary>An owned series, its external ids and the episodes that have files.</summary>
    public sealed class SeriesInfo
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public string LibraryId { get; set; }

        public string TmdbId { get; set; }

        public string TvdbId { get; set; }

        public string ImdbId { get; set; }

        public List<OwnedEpisode> Episodes { get; set; } = new List<OwnedEpisode>();
    }

    public sealed class OwnedEpisode
    {
        public int Season { get; set; }

        public int Episode { get; set; }

        /// <summary>Last episode number for multi-episode files (S01E01-E02), otherwise null.</summary>
        public int? EpisodeEnd { get; set; }
    }
}
