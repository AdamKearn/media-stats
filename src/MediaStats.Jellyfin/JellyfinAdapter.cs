using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaStats.Core.Model;
using MediaStats.Core.Platform;

namespace MediaStats.Jellyfin
{
    /// <summary>Maps Jellyfin server objects onto MediaStats' platform-neutral model.</summary>
    public sealed class JellyfinAdapter : IMediaServerAdapter
    {
        private static readonly BaseItemKind[] CatalogueKinds =
        {
            BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode,
            BaseItemKind.MusicArtist, BaseItemKind.MusicAlbum, BaseItemKind.Audio, BaseItemKind.MusicVideo,
        };

        private static readonly BaseItemKind[] PlayableKinds = { BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.Audio, BaseItemKind.MusicVideo };

        private readonly IServerApplicationHost _host;
        private readonly IUserManager _users;
        private readonly ILibraryManager _library;
        private readonly ISessionManager _sessions;

        public JellyfinAdapter(IServerApplicationHost host, IUserManager users, ILibraryManager library, ISessionManager sessions)
        {
            _host = host;
            _users = users;
            _library = library;
            _sessions = sessions;
        }

        public string PlatformName => "Jellyfin";

        public string ServerVersion => _host.ApplicationVersionString;

        public string ServerName => _host.FriendlyName;

        public IReadOnlyList<ServerUser> GetUsers() => _users.GetUsers().Select(u => new ServerUser
        {
            Id = u.Id.ToString("N"),
            Name = u.Username,
            IsAdministrator = u.HasPermission(PermissionKind.IsAdministrator),
            IsDisabled = u.HasPermission(PermissionKind.IsDisabled),
            LastActivityUtc = u.LastActivityDate,
            HasImage = u.ProfileImage != null,
            ImageTag = u.ProfileImage?.LastModified.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }).ToList();

        public IReadOnlyList<LibraryInfo> GetLibraries() => _library.GetVirtualFolders().Select(f => new LibraryInfo
        {
            Id = f.ItemId,
            Name = f.Name,
            CollectionType = f.CollectionType?.ToString(),
        }).ToList();

        public IReadOnlyList<LiveSession> GetLiveSessions()
        {
            var list = new List<LiveSession>();
            foreach (var s in _sessions.Sessions)
            {
                var np = s.NowPlayingItem;
                if (np == null || s.UserId == Guid.Empty) continue;
                var full = s.FullNowPlayingItem;
                var video = full != null ? SafeStreams(full).FirstOrDefault(x => x.Type == MediaStreamType.Video) : null;
                var audio = full != null ? SafeStreams(full).FirstOrDefault(x => x.Type == MediaStreamType.Audio && x.IsDefault) ?? SafeStreams(full).FirstOrDefault(x => x.Type == MediaStreamType.Audio) : null;
                list.Add(new LiveSession
                {
                    SessionId = s.Id,
                    UserId = s.UserId.ToString("N"),
                    UserName = s.UserName,
                    Client = s.Client,
                    AppVersion = s.ApplicationVersion,
                    DeviceName = s.DeviceName,
                    DeviceType = s.DeviceType,
                    LastActivityUtc = s.LastActivityDate,
                    ItemId = np.Id.ToString("N"),
                    ItemName = np.Name,
                    ItemType = np.Type.ToString(),
                    SeriesName = np.SeriesName,
                    SeriesId = np.SeriesId?.ToString("N"),
                    SeasonNumber = np.ParentIndexNumber,
                    EpisodeNumber = np.IndexNumber,
                    RuntimeTicks = np.RunTimeTicks,
                    PositionTicks = s.PlayState?.PositionTicks,
                    IsPaused = s.PlayState?.IsPaused ?? false,
                    PlayMethod = s.PlayState?.PlayMethod?.ToString(),
                    Transcode = MapTranscode(s.TranscodingInfo),
                    SourceVideoCodec = video?.Codec,
                    SourceAudioCodec = audio?.Codec,
                    SourceHeight = video?.Height,
                    SourceVideoRange = video != null ? VideoRange(video) : null,
                });
            }

            return list;
        }

        internal static TranscodeDetails MapTranscode(MediaBrowser.Model.Session.TranscodingInfo t)
        {
            if (t == null) return null;
            var reasons = Enum.GetValues(typeof(MediaBrowser.Model.Session.TranscodeReason)).Cast<MediaBrowser.Model.Session.TranscodeReason>()
                .Where(r => Convert.ToInt64(r, System.Globalization.CultureInfo.InvariantCulture) != 0 && t.TranscodeReasons.HasFlag(r))
                .Select(r => r.ToString()).ToArray();
            return new TranscodeDetails
            {
                IsVideoDirect = t.IsVideoDirect,
                IsAudioDirect = t.IsAudioDirect,
                VideoCodec = t.VideoCodec,
                AudioCodec = t.AudioCodec,
                Container = t.Container,
                Width = t.Width,
                Height = t.Height,
                Bitrate = t.Bitrate,
                HardwareAcceleration = t.HardwareAccelerationType?.ToString(),
                Reasons = reasons,
            };
        }

        private static IEnumerable<MediaStream> SafeStreams(BaseItem item)
        {
            try
            {
                return item.GetMediaStreams() ?? (IEnumerable<MediaStream>)Array.Empty<MediaStream>();
            }
            catch
            {
                return Array.Empty<MediaStream>();
            }
        }

        private static string VideoRange(MediaStream video)
        {
            var range = video.VideoRangeType.ToString();
            return string.IsNullOrEmpty(range) || range == "Unknown" ? video.VideoRange.ToString() : range;
        }

        /// <summary>Full metadata for one item. Called on the MediaStats worker thread.</summary>
        public MediaItemInfo Map(BaseItem item, bool includePeople, LibraryInfo library = null)
        {
            if (item == null) return null;
            var info = new MediaItemInfo
            {
                Id = item.Id.ToString("N"),
                Type = item.GetBaseItemKind().ToString(),
                Name = item.Name,
                ProductionYear = item.ProductionYear,
                PremiereDate = item.PremiereDate,
                DateAdded = item.DateCreated == default ? (DateTime?)null : item.DateCreated,
                RuntimeTicks = item.RunTimeTicks,
                OfficialRating = item.OfficialRating,
                Genres = item.Genres,
                SizeBytes = item.Size > 0 ? item.Size : (long?)null,
                Container = item.Container,
            };

            switch (item)
            {
                case Episode ep:
                    info.SeriesId = ep.SeriesId == Guid.Empty ? null : ep.SeriesId.ToString("N");
                    info.SeriesName = ep.SeriesName;
                    info.SeasonId = ep.SeasonId == Guid.Empty ? null : ep.SeasonId.ToString("N");
                    info.SeasonNumber = ep.ParentIndexNumber ?? ep.AiredSeasonNumber;
                    info.EpisodeNumber = ep.IndexNumber;
                    if (info.Genres == null || info.Genres.Length == 0) info.Genres = ep.Series?.Genres;
                    break;
                case Season season:
                    info.SeriesId = season.SeriesId == Guid.Empty ? null : season.SeriesId.ToString("N");
                    info.SeriesName = season.SeriesName;
                    info.SeasonNumber = season.IndexNumber;
                    break;
                case Audio audio:
                    info.Album = audio.Album;
                    info.AlbumId = audio.AlbumEntity?.Id.ToString("N");
                    info.AlbumArtist = audio.AlbumArtists?.FirstOrDefault();
                    info.Artists = audio.Artists?.ToArray();
                    break;
                case MusicAlbum album:
                    info.AlbumArtist = album.AlbumArtists?.FirstOrDefault();
                    info.Artists = album.Artists?.ToArray();
                    break;
            }

            if (item is IHasMediaSources)
            {
                var streams = SafeStreams(item).ToList();
                var video = streams.FirstOrDefault(x => x.Type == MediaStreamType.Video);
                var audio = streams.FirstOrDefault(x => x.Type == MediaStreamType.Audio && x.IsDefault) ?? streams.FirstOrDefault(x => x.Type == MediaStreamType.Audio);
                if (video != null)
                {
                    info.VideoCodec = video.Codec;
                    info.Width = video.Width;
                    info.Height = video.Height;
                    info.VideoRange = VideoRange(video);
                }

                if (audio != null)
                {
                    info.AudioCodec = audio.Codec;
                    info.AudioLanguage = audio.Language;
                }

                var total = streams.Where(x => x.BitRate.HasValue).Sum(x => (long)x.BitRate.Value);
                info.Bitrate = total > 0 ? total : (long?)null;
            }

            if (library != null)
            {
                info.LibraryId = library.Id;
                info.LibraryName = library.Name;
            }
            else
            {
                var folder = SafeCollectionFolder(item);
                info.LibraryId = folder?.Id.ToString("N");
                info.LibraryName = folder?.Name;
            }

            if (includePeople)
            {
                try
                {
                    var target = item is Episode e && e.Series != null ? (BaseItem)e.Series : item;
                    var people = _library.GetPeople(target);
                    info.Actors = people.Where(p => p.IsType(PersonKind.Actor) || p.IsType(PersonKind.GuestStar)).OrderBy(p => p.SortOrder ?? int.MaxValue).Select(p => p.Name).Take(15).ToArray();
                    info.Directors = _library.GetPeople(item).Where(p => p.IsType(PersonKind.Director)).Select(p => p.Name).Take(5).ToArray();
                }
                catch
                {
                    // people metadata is optional
                }
            }

            return info;
        }

        private BaseItem SafeCollectionFolder(BaseItem item)
        {
            try
            {
                return _library.GetCollectionFolders(item).FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        public IReadOnlyList<MissingEpisodeInfo> GetMissingEpisodes(CancellationToken cancellationToken)
        {
            var list = new List<MissingEpisodeInfo>();
            const int page = 1000;
            for (var start = 0; ; start += page)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var items = _library.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { BaseItemKind.Episode },
                    Recursive = true,
                    IsVirtualItem = true,
                    StartIndex = start,
                    Limit = page,
                });
                foreach (var ep in items.OfType<Episode>())
                {
                    list.Add(new MissingEpisodeInfo
                    {
                        Id = ep.Id.ToString("N"),
                        SeriesId = ep.SeriesId == Guid.Empty ? null : ep.SeriesId.ToString("N"),
                        SeriesName = ep.SeriesName,
                        SeasonNumber = ep.ParentIndexNumber ?? ep.AiredSeasonNumber,
                        EpisodeNumber = ep.IndexNumber,
                        Name = ep.Name,
                        PremiereDate = ep.PremiereDate,
                    });
                }

                if (items.Count < page) break;
            }

            return list;
        }

        public IReadOnlyList<CollectionMovieInfo> GetCollectionMovies(CancellationToken cancellationToken)
        {
            var list = new List<CollectionMovieInfo>();
            foreach (var lib in GetLibraries())
            {
                if (!Guid.TryParse(lib.Id, out var libId)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                var items = _library.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { BaseItemKind.Movie },
                    Recursive = true,
                    IsVirtualItem = false,
                    AncestorIds = new[] { libId },
                });
                foreach (var m in items)
                {
                    list.Add(new CollectionMovieInfo
                    {
                        Id = m.Id.ToString("N"),
                        Name = m.Name,
                        ProductionYear = m.ProductionYear,
                        LibraryId = lib.Id,
                        TmdbId = m.GetProviderId(MetadataProvider.Tmdb),
                        ImdbId = m.GetProviderId(MetadataProvider.Imdb),
                        TmdbCollectionId = m.GetProviderId(MetadataProvider.TmdbCollection),
                    });
                }
            }

            return list;
        }

        public IReadOnlyList<SeriesInfo> GetSeries(CancellationToken cancellationToken)
        {
            var list = new List<SeriesInfo>();
            foreach (var lib in GetLibraries())
            {
                if (!Guid.TryParse(lib.Id, out var libId)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                var byId = new Dictionary<Guid, SeriesInfo>();
                foreach (var s in _library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { BaseItemKind.Series }, Recursive = true, IsVirtualItem = false, AncestorIds = new[] { libId } }))
                {
                    var info = new SeriesInfo
                    {
                        Id = s.Id.ToString("N"),
                        Name = s.Name,
                        LibraryId = lib.Id,
                        TmdbId = s.GetProviderId(MetadataProvider.Tmdb),
                        TvdbId = s.GetProviderId(MetadataProvider.Tvdb),
                        ImdbId = s.GetProviderId(MetadataProvider.Imdb),
                    };
                    byId[s.Id] = info;
                    list.Add(info);
                }

                if (byId.Count == 0) continue;
                const int page = 1000;
                for (var start = 0; ; start += page)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var eps = _library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { BaseItemKind.Episode }, Recursive = true, IsVirtualItem = false, AncestorIds = new[] { libId }, StartIndex = start, Limit = page });
                    foreach (var ep in eps.OfType<Episode>())
                    {
                        var season = ep.ParentIndexNumber ?? ep.AiredSeasonNumber;
                        if (season == null || ep.IndexNumber == null || !byId.TryGetValue(ep.SeriesId, out var s)) continue;
                        s.Episodes.Add(new OwnedEpisode { Season = season.Value, Episode = ep.IndexNumber.Value, EpisodeEnd = ep.IndexNumberEnd });
                    }

                    if (eps.Count < page) break;
                }
            }

            return list;
        }

        public IEnumerable<MediaItemInfo> EnumerateLibrary(CancellationToken cancellationToken)
        {
            // Number of users who have each item marked as played (one indexed query per user).
            var playedBy = new Dictionary<Guid, int>();
            foreach (var user in _users.GetUsers())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ids = _library.GetItemIds(new InternalItemsQuery(user) { IncludeItemTypes = PlayableKinds, Recursive = true, IsPlayed = true, IsVirtualItem = false });
                foreach (var id in ids) playedBy[id] = playedBy.TryGetValue(id, out var n) ? n + 1 : 1;
            }

            var seen = new HashSet<Guid>();
            foreach (var lib in GetLibraries())
            {
                if (!Guid.TryParse(lib.Id, out var libId)) continue;
                const int page = 500;
                for (var start = 0; ; start += page)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var items = _library.GetItemList(new InternalItemsQuery
                    {
                        IncludeItemTypes = CatalogueKinds,
                        Recursive = true,
                        IsVirtualItem = false,
                        AncestorIds = new[] { libId },
                        StartIndex = start,
                        Limit = page,
                    });
                    if (items.Count == 0) break;
                    foreach (var item in items)
                    {
                        if (!seen.Add(item.Id)) continue;
                        var info = Map(item, includePeople: false, library: lib);
                        if (playedBy.TryGetValue(item.Id, out var n)) info.PlayedUserCount = n;
                        else if (PlayableKinds.Contains(item.GetBaseItemKind())) info.PlayedUserCount = 0;
                        yield return info;
                    }

                    if (items.Count < page) break;
                }
            }
        }
    }
}
