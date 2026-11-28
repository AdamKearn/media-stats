using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using MediaStats.Core.Model;
using MediaStats.Core.Platform;

namespace MediaStats.Emby
{
    /// <summary>
    /// Maps Emby server objects onto MediaStats' model. Emby's public API addresses items by their
    /// numeric internal id and users by their GUID, so those are the ids MediaStats stores.
    /// </summary>
    public sealed class EmbyAdapter : IMediaServerAdapter
    {
        internal static readonly string[] CatalogueTypes = { "Movie", "Series", "Season", "Episode", "MusicArtist", "MusicAlbum", "Audio", "MusicVideo" };
        private static readonly string[] PlayableTypes = { "Movie", "Episode", "Audio", "MusicVideo" };

        private readonly IServerApplicationHost _host;
        private readonly IUserManager _users;
        private readonly ILibraryManager _library;
        private readonly ISessionManager _sessions;

        public EmbyAdapter(IServerApplicationHost host, IUserManager users, ILibraryManager library, ISessionManager sessions)
        {
            _host = host;
            _users = users;
            _library = library;
            _sessions = sessions;
        }

        public string PlatformName => "Emby";

        public string ServerVersion => _host.ApplicationVersion?.ToString();

        public string ServerName => _host.FriendlyName;

        internal static string UserId(User u) => u.Id.ToString("N");

        internal static string ItemId(BaseItem i) => i.InternalId.ToString(CultureInfo.InvariantCulture);

        public IReadOnlyList<ServerUser> GetUsers() => _users.GetUserList(new MediaBrowser.Model.Querying.UserQuery()).Select(u => new ServerUser
        {
            Id = UserId(u),
            Name = u.Name,
            IsAdministrator = u.Policy?.IsAdministrator ?? false,
            IsDisabled = u.Policy?.IsDisabled ?? false,
            LastActivityUtc = u.LastActivityDate?.UtcDateTime,
            HasImage = u.HasImage(ImageType.Primary),
            ImageTag = u.HasImage(ImageType.Primary) ? u.GetImageInfo(ImageType.Primary, 0)?.DateModified.Ticks.ToString(CultureInfo.InvariantCulture) : null,
        }).ToList();

        public IReadOnlyList<LibraryInfo> GetLibraries() => _library.GetVirtualFolders().Select(f => new LibraryInfo
        {
            Id = f.ItemId,
            Name = f.Name,
            CollectionType = f.CollectionType,
        }).ToList();

        public IReadOnlyList<LiveSession> GetLiveSessions()
        {
            var list = new List<LiveSession>();
            foreach (var s in _sessions.Sessions)
            {
                var np = s.NowPlayingItem;
                if (np == null || string.IsNullOrEmpty(s.UserId)) continue;
                var full = s.FullNowPlayingItem;
                var streams = full != null ? SafeStreams(full) : new List<MediaStream>();
                var video = streams.FirstOrDefault(x => x.Type == MediaStreamType.Video);
                var audio = streams.FirstOrDefault(x => x.Type == MediaStreamType.Audio && x.IsDefault) ?? streams.FirstOrDefault(x => x.Type == MediaStreamType.Audio);
                list.Add(new LiveSession
                {
                    SessionId = s.Id,
                    UserId = s.UserId,
                    UserName = s.UserName,
                    Client = s.Client,
                    AppVersion = s.ApplicationVersion,
                    DeviceName = s.DeviceName,
                    DeviceType = s.DeviceType,
                    LastActivityUtc = s.LastActivityDate.UtcDateTime,
                    ItemId = np.Id,
                    ItemName = np.Name,
                    ItemType = np.Type,
                    SeriesName = np.SeriesName,
                    SeriesId = np.SeriesId,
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
                HardwareAcceleration = t.VideoEncoderIsHardware ? (t.VideoEncoderHwAccel ?? "hardware") : null,
                Reasons = t.TranscodeReasons?.Select(r => r.ToString()).ToArray(),
            };
        }

        private static List<MediaStream> SafeStreams(BaseItem item)
        {
            try
            {
                return item.GetMediaStreams() ?? new List<MediaStream>();
            }
            catch
            {
                return new List<MediaStream>();
            }
        }

        private static string VideoRange(MediaStream video)
        {
            var extended = video.ExtendedVideoType.ToString();
            if (!string.IsNullOrEmpty(extended) && extended != "None" && extended != "Unknown") return extended;
            return string.IsNullOrEmpty(video.VideoRange) ? null : video.VideoRange;
        }

        public MediaItemInfo Map(BaseItem item, bool includePeople, LibraryInfo library = null)
        {
            if (item == null) return null;
            var info = new MediaItemInfo
            {
                Id = ItemId(item),
                Type = item.GetType().Name,
                Name = item.Name,
                ProductionYear = item.ProductionYear,
                PremiereDate = item.PremiereDate?.UtcDateTime,
                DateAdded = item.DateCreated == default ? (DateTime?)null : item.DateCreated.UtcDateTime,
                RuntimeTicks = item.RunTimeTicks,
                OfficialRating = item.OfficialRating,
                Genres = item.Genres,
                SizeBytes = item.Size > 0 ? item.Size : (long?)null,
                Container = item.Container,
            };

            switch (item)
            {
                case Episode ep:
                    info.SeriesId = ep.SeriesId > 0 ? ep.SeriesId.ToString(CultureInfo.InvariantCulture) : null;
                    info.SeriesName = ep.SeriesName;
                    info.SeasonId = ep.Season != null ? ItemId(ep.Season) : null;
                    info.SeasonNumber = ep.ParentIndexNumber;
                    info.EpisodeNumber = ep.IndexNumber;
                    if (info.Genres == null || info.Genres.Length == 0) info.Genres = ep.Series?.Genres;
                    break;
                case Season season:
                    info.SeriesId = season.SeriesId > 0 ? season.SeriesId.ToString(CultureInfo.InvariantCulture) : null;
                    info.SeriesName = season.SeriesName;
                    info.SeasonNumber = season.IndexNumber;
                    break;
                case Audio audio:
                    info.Album = audio.Album;
                    info.AlbumId = audio.AlbumId > 0 ? audio.AlbumId.ToString(CultureInfo.InvariantCulture) : null;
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
                var streams = SafeStreams(item);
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
                info.LibraryId = folder != null ? ItemId(folder) : null;
                info.LibraryName = folder?.Name;
            }

            if (includePeople)
            {
                try
                {
                    var target = item is Episode e && e.Series != null ? (BaseItem)e.Series : item;
                    info.Actors = _library.GetItemPeople(target).Where(p => p.Type == PersonType.Actor || p.Type == PersonType.GuestStar).Select(p => p.Name).Take(15).ToArray();
                    info.Directors = _library.GetItemPeople(item).Where(p => p.Type == PersonType.Director).Select(p => p.Name).Take(5).ToArray();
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
                    IncludeItemTypes = new[] { "Episode" },
                    Recursive = true,
                    IsVirtualItem = true,
                    StartIndex = start,
                    Limit = page,
                });
                foreach (var ep in items.OfType<Episode>())
                {
                    list.Add(new MissingEpisodeInfo
                    {
                        Id = ItemId(ep),
                        SeriesId = ep.SeriesId > 0 ? ep.SeriesId.ToString(CultureInfo.InvariantCulture) : null,
                        SeriesName = ep.SeriesName,
                        SeasonNumber = ep.ParentIndexNumber,
                        EpisodeNumber = ep.IndexNumber,
                        Name = ep.Name,
                        PremiereDate = ep.PremiereDate?.UtcDateTime,
                    });
                }

                if (items.Length < page) break;
            }

            return list;
        }

        public IReadOnlyList<CollectionMovieInfo> GetCollectionMovies(CancellationToken cancellationToken)
        {
            var list = new List<CollectionMovieInfo>();
            foreach (var lib in GetLibraries())
            {
                if (!long.TryParse(lib.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var libId)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                var items = _library.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = new[] { "Movie" },
                    Recursive = true,
                    IsVirtualItem = false,
                    AncestorIds = new[] { libId },
                });
                foreach (var m in items)
                {
                    list.Add(new CollectionMovieInfo
                    {
                        Id = ItemId(m),
                        Name = m.Name,
                        ProductionYear = m.ProductionYear,
                        LibraryId = lib.Id,
                        TmdbId = m.GetProviderId(MetadataProviders.Tmdb),
                        ImdbId = m.GetProviderId(MetadataProviders.Imdb),
                        TmdbCollectionId = m.GetProviderId(MetadataProviders.TmdbCollection),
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
                if (!long.TryParse(lib.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var libId)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                var byId = new Dictionary<long, SeriesInfo>();
                foreach (var s in _library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { "Series" }, Recursive = true, IsVirtualItem = false, AncestorIds = new[] { libId } }))
                {
                    var info = new SeriesInfo
                    {
                        Id = ItemId(s),
                        Name = s.Name,
                        LibraryId = lib.Id,
                        TmdbId = s.GetProviderId(MetadataProviders.Tmdb),
                        TvdbId = s.GetProviderId(MetadataProviders.Tvdb),
                        ImdbId = s.GetProviderId(MetadataProviders.Imdb),
                    };
                    byId[s.InternalId] = info;
                    list.Add(info);
                }

                if (byId.Count == 0) continue;
                const int page = 1000;
                for (var start = 0; ; start += page)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var eps = _library.GetItemList(new InternalItemsQuery { IncludeItemTypes = new[] { "Episode" }, Recursive = true, IsVirtualItem = false, AncestorIds = new[] { libId }, StartIndex = start, Limit = page });
                    foreach (var ep in eps.OfType<Episode>())
                    {
                        if (ep.ParentIndexNumber == null || ep.IndexNumber == null || !byId.TryGetValue(ep.SeriesId, out var s)) continue;
                        s.Episodes.Add(new OwnedEpisode { Season = ep.ParentIndexNumber.Value, Episode = ep.IndexNumber.Value, EpisodeEnd = ep.IndexNumberEnd });
                    }

                    if (eps.Length < page) break;
                }
            }

            return list;
        }

        public IEnumerable<MediaItemInfo> EnumerateLibrary(CancellationToken cancellationToken)
        {
            var playedBy = new Dictionary<long, int>();
            foreach (var user in _users.GetUserList(new MediaBrowser.Model.Querying.UserQuery()))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ids = _library.GetInternalItemIds(new InternalItemsQuery(user) { IncludeItemTypes = PlayableTypes, Recursive = true, IsPlayed = true, IsVirtualItem = false });
                foreach (var id in ids) playedBy[id] = playedBy.TryGetValue(id, out var n) ? n + 1 : 1;
            }

            var seen = new HashSet<long>();
            foreach (var lib in GetLibraries())
            {
                if (!long.TryParse(lib.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var libId)) continue;
                const int page = 500;
                for (var start = 0; ; start += page)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var items = _library.GetItemList(new InternalItemsQuery
                    {
                        IncludeItemTypes = CatalogueTypes,
                        Recursive = true,
                        IsVirtualItem = false,
                        AncestorIds = new[] { libId },
                        StartIndex = start,
                        Limit = page,
                    });
                    if (items.Length == 0) break;
                    foreach (var item in items)
                    {
                        if (!seen.Add(item.InternalId)) continue;
                        var info = Map(item, includePeople: false, library: lib);
                        if (playedBy.TryGetValue(item.InternalId, out var n)) info.PlayedUserCount = n;
                        else if (PlayableTypes.Contains(info.Type)) info.PlayedUserCount = 0;
                        yield return info;
                    }

                    if (items.Length < page) break;
                }
            }
        }
    }
}
