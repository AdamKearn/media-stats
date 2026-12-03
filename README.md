# MediaStats

Analytics and statistics for **Jellyfin** and **Emby** media servers: a dashboard that shows how your server is used, built on its own playback history database.

MediaStats records every playback session itself (it does not rely on the server's own history), indexes your library, takes daily library snapshots, and presents the results in an administrator-only dashboard inside the server's web UI.

It is a single, self-contained plugin. There is no separate website, service or port: the dashboard is rendered directly inside the Emby/Jellyfin dashboard page, adopts the active server theme (background, light/dark and accent colour) and uses your existing administrator session.

![MediaStats dashboard tour: Overview, Users, Library, Missing, Playback, Popularity, Activity, Export and Settings](docs/media/demo.webp)

<sub>A tour of the dashboard using generated demo data (sped up). [Watch it in full quality (MP4)](docs/media/demo.mp4).</sub>

---

## Contents

- [Features](#features)
- [Supported platforms](#supported-platforms)
- [Installation](#installation)
- [Using the dashboard](#using-the-dashboard)
- [Configuration](#configuration)
- [How data is collected](#how-data-is-collected)
- [Database, backup and restore](#database-backup-and-restore)
- [Building from source](#building-from-source)
- [Testing and verification status](#testing-and-verification-status)
- [Troubleshooting](#troubleshooting)
- [Known limitations](#known-limitations)
- [Architecture](#architecture)

---

## Features

**Overview dashboard**
- Date ranges: today, yesterday, last 7/30/90 days, this year, all time, custom.
- Summary cards with change against the previous period of equal length: plays, watch time, active users, movies and episodes watched, average session, most popular title, average daily watch time.
- Viewing activity over time (plays or hours) with the previous period overlaid.
- Weekday × hour heatmap, plus activity by hour of day and by day of week (in the viewer's local time).
- Content breakdown by media type, most-watched genres, top movies / TV shows / episodes / music with artwork.
- Now playing: live sessions with progress, play method and transcode details.

**Users**
- All users with last activity, plays, watch time, average session, favourite media type and top genre (sortable).
- Leaderboard by watch time, plays, movies, TV, music, longest sessions, recent activity, completion rate or active days.
- Per-user dashboard: totals, activity over time, viewing habits heatmap, favourite genres / actors / directors, most-watched series and movies, clients and devices, full paginated playback history (date, duration, completion, device, play method), and per-user exports.

**Library**
- Movies: count, storage, total and average runtime, watched vs unwatched, never watched, recently added, oldest and newest, and breakdowns by genre, release year, decade, certification, resolution, video codec, audio codec, container, audio language and dynamic range.
- TV: series, seasons, episodes, storage, runtime, episodes per series, series with the most episodes / seasons / unwatched episodes, recently added series and episodes, watched vs unwatched episodes.
- Music: artists, albums, tracks, runtime, genres, formats, most-played artists, albums and tracks.
- Growth: items added per day/week/month, plus library size and storage over time from daily snapshots.

**Playback**
- Direct play, direct stream and transcode share and trend; video vs audio-only transcodes; hardware-accelerated transcodes.
- Transcode reasons as reported by the server; the most-transcoded content.
- Quality: source and delivered resolution, HDR vs SDR, video and audio codecs, source bitrate bands, transcode target codec and acceleration.
- Clients (with direct-play percentage per client), devices, browser vs app.

**Popularity**
- Rank movies, TV shows, episodes, genres, actors, directors or music by plays, watch time, unique viewers, completion rate, most rewatched or most abandoned, for the selected period or all time. A title watched 100 times by one person is shown separately from one watched once by 100 people.

**Missing**
- **TV shows:** every series with aired episodes you don't have, summarised per season ("Season 3 · all 10", "Season 1 · 2 of 12"). Click a season to see the individual episodes with their air dates. Unaired episodes are not counted, specials are optional, multi-episode files (S01E01-E02) count for every episode they hold, and the series filter narrows the list.
- **Movie collections:** the released films you don't own from each collection you have at least one film from (for example, the 2 parts of a trilogy you're missing), with posters and links to TMDb.
- Both use a free **TMDb API key** (Settings → Missing content). Your server only stores what you own; recent Emby versions don't keep records of missing past episodes or collection membership. Each series and movie is matched to TMDb by its TMDb, IMDb or TVDB id, then compared against TMDb's season and collection listings.
- **Requests:** the first check runs in the background and takes a few minutes on a large library. The results are cached (shows, seasons and collections for 7 days, movie details for 30, id lookups for 90), so later visits make few requests. Only those ids and your key are sent to TMDb, and without a key MediaStats never contacts it.
- **Without a key** the TV view falls back to the missing episodes the server lists itself, which is often only upcoming ones.

**Activity feed**
- Playback started / completed / stopped, items added to the library and users becoming active, filterable by user, activity type, media type and date range. Each entry opens its full detail.

**Exports**
- User statistics, playback history, popular content, library catalogue, library growth, activity feed, or a complete report, as **CSV** or **JSON** (the complete CSV report is a ZIP of tables). Exports can be limited to one user and date range, and can anonymise usernames. Full SQLite database backup download.

**Settings**
- Collection on/off, progress save interval, session timeout, minimum play time, completion threshold, device/client collection, snapshot frequency, retention periods, excluded users and libraries, always-anonymise exports, optional TMDb API key, database directory, maintenance actions and a confirmed "clear history".

Every statistic is computed from collected data. Where history is not yet available, the dashboard shows when collection started.

## Supported platforms

| Platform | Built against | Target framework | Package |
|---|---|---|---|
| **Jellyfin** | `Jellyfin.Controller` **12.4.0** (targetAbi `12.4.0.0`) | net10.0 | `MediaStats.Jellyfin.dll` |
| **Emby** | `MediaBrowser.Server.Core` **4.9.1.90** | netstandard2.0 | `MediaStats.Emby.dll` |

Both projects build against the official SDK packages. See [Testing and verification status](#testing-and-verification-status) for what has and has not been verified on a live server.

**Jellyfin 10.11 and earlier** are not supported by this build: Jellyfin plugins are tied to the server ABI they were compiled against. Supporting 10.11 means building against `Jellyfin.Controller` 10.11.x for net9.0 (see [Building from source](#building-from-source)).

## Installation

Download the DLL for your server from the [latest release](https://github.com/AdamKearn/media-stats/releases/latest) (or build it yourself), then install it manually. Each platform is a single DLL.

### Jellyfin

1. Stop Jellyfin.
2. Create a folder `MediaStats` inside your Jellyfin `plugins` directory:
   - Linux (package): `/var/lib/jellyfin/plugins/`
   - Docker: `/config/plugins/` (inside the container)
   - Windows: `%ProgramData%\Jellyfin\Server\plugins\`
   - macOS: `~/.local/share/jellyfin/plugins/`
3. Copy `MediaStats.Jellyfin.dll` into that folder. (If an earlier ZIP build left a `MediaStats.Core.dll` there, delete it; the core is now built into the plugin DLL.)
4. Start Jellyfin. **MediaStats** appears in the dashboard sidebar (Dashboard → Plugins also lists it).

### Emby

1. Stop Emby Server.
2. Copy `MediaStats.Emby.dll` into Emby's `plugins` directory:
   - Linux (package): `/var/lib/emby/plugins/`
   - Docker: `/config/plugins/`
   - Windows: `%AppData%\Emby-Server\programdata\plugins\`
3. Start Emby Server. **MediaStats** appears in the server dashboard menu.

After the first start, MediaStats indexes the library (scheduled task *MediaStats: library snapshot*). Playback is recorded from that point on.

### Upgrading

Replace the plugin files with the new version and restart. The database and settings live outside the plugin files and are kept. After restarting, hard-refresh the server dashboard in your browser (**Ctrl+F5**) — the web client caches plugin pages. Database schema changes are applied automatically by forward-only migrations.

## Using the dashboard

Open **MediaStats** from the server dashboard menu. The dashboard renders directly in that page (no iframe or pop-out), uses your existing administrator session, and matches the server's light or dark theme. Sections are tabs across the top: Overview, Users, Library, Playback, Popularity, Activity, Export and Settings.

On a brand-new server the overview says MediaStats is waiting for the first playback; statistics appear within a minute of something being played.

Non-administrators cannot load any data: every data endpoint requires an administrator on both platforms.

## Configuration

Open **Settings** inside MediaStats. Settings are stored in the server's normal plugin configuration file, so they survive plugin updates and are included in server configuration backups.

| Setting | Default | Notes |
|---|---|---|
| Collect analytics | On | Pauses all collection when off; existing data is kept. |
| Progress save interval | 60 s | How often in-progress sessions are written to disk. Events are always processed in memory. |
| Session timeout | 10 min | Sessions with no events for this long are closed (clients that never send "stopped"). |
| Minimum play time | 30 s | Shorter sessions are discarded. |
| Completion threshold | 90 % | Playback ending at or past this point counts as completed (or when the server reports it played to completion). |
| Collect device & client info | On | Client app, version and device name per session. |
| Library snapshot frequency | 24 h | How often the library is re-indexed and a snapshot taken. |
| Detailed history retention | 0 (forever) | Raw sessions older than this are removed during nightly maintenance; totals remain available through hourly aggregates. |
| Activity feed retention | 365 days | |
| Snapshot retention | 0 (forever) | |
| Excluded users / libraries | none | Not tracked, and hidden from all statistics. |
| Always anonymise exports | Off | Replaces usernames, user ids and device names in exports. |
| Database directory | plugin data folder | Takes effect after restart; existing data is not moved. |

Data is only ever deleted by the retention settings you configure, or by **Clear all history**, which requires typing `DELETE`.

## How data is collected

- **Playback events.** MediaStats subscribes to the server's playback start, progress and stop events. Handlers copy a few values and enqueue them; all processing and database writes happen on one background thread, so playback threads never wait on the database.
- **Watch time** is time spent un-paused between events. If a client goes quiet for more than 3 minutes, elapsed time is not trusted and only the change in playback position is counted, so disconnects or unreported pauses cannot inflate watch time. Seeking never adds watch time.
- **De-duplication.** A playback is identified by server session + user + item (the server's `PlaySessionId` changes when audio tracks or quality change, so it is deliberately not used). Repeated "started" events continue the same session, a second "stopped" is ignored, and late progress after a stop does not reopen it. Starting a new item on the same session closes the previous one.
- **Unclean endings.** Sessions with no events are closed after the timeout, ending at their last sign of activity. Sessions left open by a crash or restart are closed on the next start, using the last persisted progress. A graceful shutdown closes all open sessions.
- **Library.** Items added, updated or removed are applied incrementally from library events. A scheduled full scan reconciles deletions and records the daily snapshot. "Watched" in library statistics means marked played by any user on the server, or completed in MediaStats history.
- **Aggregates.** Each closed session is also rolled up into hourly aggregates per user and media type. These keep totals and activity charts accurate after raw history is removed by retention.

## Database, backup and restore

MediaStats uses its own SQLite database (`mediastats.db`, WAL mode).

| Platform | Default location |
|---|---|
| Jellyfin | `<jellyfin data>/plugins/configurations/MediaStats/data/mediastats.db` |
| Emby | `<emby data>/plugins/configurations/MediaStats/data/mediastats.db` |

The exact path is shown under **Settings → Database**.

**Backup:** use **Export → Download database** (or Settings → Export database). This produces a consistent copy (`VACUUM INTO`) while the server is running. You can also copy the file while the server is stopped (include `mediastats.db-wal` if present).

**Restore:** stop the server, replace `mediastats.db` with the backup (delete any `-wal`/`-shm` files next to it), and start the server.

**Size:** roughly 1 KB per playback session plus the library index. Nightly maintenance applies retention and rebuilds aggregates; on Sundays it also compacts the file.

## Building from source

Requirements: **.NET 10 SDK** (builds the net10.0 Jellyfin plugin and the netstandard2.0 Emby plugin). Node.js is not required; the dashboard is plain HTML/CSS/JS.

```bash
dotnet build MediaStats.slnx -c Release
dotnet test tests/MediaStats.Tests
./build/package.sh            # tests, builds and writes dist/MediaStats.{Jellyfin,Emby}.dll + SHA256SUMS.txt
```

Project layout:

```
src/MediaStats.Core       shared engine (netstandard2.0): models, SQLite storage and migrations,
                          playback tracker, library collector, analytics, exports, API router;
                          Web/ holds the dashboard component (embedded into each plugin as plugin pages)
src/MediaStats.Jellyfin   Jellyfin host (net10.0): plugin, hosted service, controller, tasks, adapter;
                          compiles the core sources in so Jellyfin gets a single DLL
src/MediaStats.Emby       Emby host (netstandard2.0): plugin, entry point, service, tasks, adapter;
                          compiles the core sources in so Emby gets a single DLL
tests/MediaStats.Tests    xUnit tests
tools/MediaStats.DevServer  development-only server with simulated data (not shipped)
build/package.sh          release packaging (single DLL per platform)
.github/workflows         CI on every push; tagged pushes (v1.2.3) publish a GitHub release
```

**UI development:** `dotnet run --project tools/MediaStats.DevServer` simulates 90 days of playback through the real engine and emulates the server web client (a host page with a stub `ApiClient`, the real Jellyfin plugin page and the `configurationpage` endpoint) at `http://localhost:8099/web/index.html` (`?theme=light` for a light server theme, `-- --days 0` for an empty server). UI files are read from disk, so edits only need a refresh.

**Other Jellyfin versions:** change `JellyfinVersion`, `JellyfinTargetAbi` and (for 10.11) `TargetFramework` to `net9.0` in `src/MediaStats.Jellyfin/MediaStats.Jellyfin.csproj`, then rebuild. API differences between Jellyfin versions may need small code changes.

## Testing and verification status

**Verified:**
- Both plugins compile against the official SDK packages listed above.
- 85 automated tests pass (`dotnet test`), covering:
  - playback session creation, progress persistence and completion;
  - pause and seek handling, duplicate-event suppression, timeouts, crash recovery and graceful shutdown;
  - user statistics, leaderboards, date-range filtering, previous periods and time-zone bucketing;
  - popularity metrics (unique viewers, rewatch, abandoned);
  - library scans, pruning, snapshots, growth and incremental events;
  - hourly aggregation and retention;
  - database persistence, migrations, rollback and backup;
  - every API endpoint, input validation and injection attempts, settings, CSV/JSON/ZIP exports and anonymisation.
- Storage tests run against **both** SQLite providers: Microsoft.Data.Sqlite (used on Jellyfin) and the native binding (used on Emby).
- The dashboard was rendered in a browser against the real engine and API with simulated data, in dark and light themes and at phone width.

**Not yet verified on a live server.** No Jellyfin or Emby instance was available during development, so the following have not been tested end to end:
- plugin loading and discovery on the server;
- the dashboard rendering inside each server's web UI (plugin page controller, `configurationpage` loading, theme detection);
- authentication and administrator enforcement in the hosts (`RequiresElevation` on Jellyfin, `[Authenticated(Roles = "Admin")]` plus an explicit check on Emby);
- the mapping of real server events and metadata (media streams, people, transcode info);
- scheduled task registration;
- on Emby, locating the server's native SQLite library at runtime (see below).

Please report results from real servers. These items are the first to check if something does not work.

## Troubleshooting

- **Dashboard looks outdated or broken after an update.** Hard-refresh the browser (**Ctrl+F5**); the server web client caches plugin pages.
- **MediaStats is not in the menu.** Check the server log for `MediaStats`. On Jellyfin, check the server version matches the supported version above (Jellyfin writes the plugin's `meta.json` itself on first load).
- **"Administrator access required".** Sign in to the server as an administrator and open MediaStats from the dashboard.
- **"MediaStats failed to load".** The plugin page could not fetch its script files through the server's `configurationpage` endpoint. Check the server log, and make sure the plugin DLL is the same version on disk as the one the server loaded (restart after updating).
- **Emby: "No usable native SQLite library found".** MediaStats looks for `e_sqlite3` / `sqlite3` next to the Emby server binaries, in `../lib`, and on the OS library path (`libsqlite3.so.0` on Linux, `winsqlite3.dll` on Windows). On minimal Linux images, install the system SQLite package (for example `apt install libsqlite3-0`).
- **Library pages are empty.** Run *Scan library now* in Settings, or the *MediaStats: library snapshot* scheduled task.
- **No playback appears.** Check that collection is enabled and that the user/library is not excluded. Sessions shorter than the minimum play time are discarded.

## Known limitations

- Playback that happened before MediaStats was installed is not imported. Library "items added" charts use the server's date-added metadata, so they do include older items; they do not include items that have since been deleted.
- Library size and storage over time are only known from the first snapshot onwards.
- Operating system is not reported: neither server exposes it reliably for playback sessions. Device name and client are reported instead.
- "Browser vs app" is inferred from the client name (for example "Jellyfin Web").
- Watch time is counted on the day a session started.
- Collections and franchises are not part of the playback statistics (genres, actors and directors are). Movies and series with no TMDb, IMDb or TVDB id in their metadata can't be matched on TMDb, so the Missing page doesn't check them; it shows how many were skipped.
- The Missing view uses TMDb's episode numbering. Shows that your server numbers differently (TVDB "absolute" or DVD order, some anime) can show false gaps.
- Episode cast is attributed to the series, which is how both servers model regular cast.
- Changing the database directory requires a restart and does not move existing data.

## Architecture

```
Server events ──► Host adapter ──► WorkQueue (single background thread)
 (Jellyfin/Emby)    (maps to                 │
                     PlaybackEvent)          ▼
                                       PlaybackTracker ──► SQLite (WAL)
Library events ──► LibraryCollector ─────────────────────►   │
Scheduled tasks ─► full scan / snapshot / maintenance ────►   │
                                                              ▼
Server plugin page ──► loads dashboard JS/CSS via the server's configurationpage endpoint
  └─ MediaStatsApp.mount() ──► ApiClient ──► /MediaStats/Api (admin) ──► ApiRouter ──► StatsService (cached SQL)
```

- **Shared core** (netstandard2.0) has no third-party dependencies, including JSON, to avoid version conflicts with assemblies the servers already load.
- **SQLite access** sits behind a small interface. Jellyfin uses the server's own `Microsoft.Data.Sqlite`. The Emby SDK exposes no SQLite API, so Emby uses a native binding resolved at runtime.
- **Native UI:** the dashboard is a dependency-free component embedded in the plugin assembly as standard plugin pages and mounted into the server's own page. All styles are scoped under `.ms-root` (enforced by a test) so nothing leaks into the server UI, and navigation is internal so the server's URL routing is untouched.
- **Security:** data endpoints require an administrator in the host and are re-checked in the router. All SQL is parameterised; identifiers that vary (sort keys, group columns) come from fixed whitelists. Query parameters are validated and paginated. CSV output neutralises spreadsheet formulas. The dashboard uses the server web client's own `ApiClient` session and never puts the token in a URL.

## License

Icons in the dashboard are from [Lucide](https://lucide.dev) (ISC licence).
