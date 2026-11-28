using System.Collections.Generic;
using System.Threading;
using MediaStats.Core.Model;

namespace MediaStats.Core.Platform
{
    /// <summary>
    /// Read-only view of the host media server, implemented separately for Emby and Jellyfin.
    /// Implementations must only report information the server actually exposes.
    /// </summary>
    public interface IMediaServerAdapter
    {
        /// <summary>"Emby" or "Jellyfin".</summary>
        string PlatformName { get; }

        string ServerVersion { get; }

        string ServerName { get; }

        IReadOnlyList<ServerUser> GetUsers();

        IReadOnlyList<LibraryInfo> GetLibraries();

        IReadOnlyList<LiveSession> GetLiveSessions();

        /// <summary>
        /// Enumerates catalogue items for a full library scan: Movie, Series, Season, Episode,
        /// MusicArtist, MusicAlbum, Audio (and MusicVideo). Must stream rather than materialise.
        /// </summary>
        IEnumerable<MediaItemInfo> EnumerateLibrary(CancellationToken cancellationToken);

        /// <summary>
        /// Episodes the server's own metadata lists but that have no media file (virtual episodes),
        /// including unaired ones. Empty when the server does not track missing episodes.
        /// </summary>
        IReadOnlyList<MissingEpisodeInfo> GetMissingEpisodes(CancellationToken cancellationToken);

        /// <summary>Owned movies with the TMDb movie / collection ids from the server's metadata.</summary>
        IReadOnlyList<CollectionMovieInfo> GetCollectionMovies(CancellationToken cancellationToken);

        /// <summary>Owned series with their external ids and the season/episode numbers that have files.</summary>
        IReadOnlyList<SeriesInfo> GetSeries(CancellationToken cancellationToken);
    }
}
