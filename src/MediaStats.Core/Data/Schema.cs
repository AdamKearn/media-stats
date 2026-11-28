namespace MediaStats.Core.Data
{
    /// <summary>
    /// Forward-only schema migrations, tracked with PRAGMA user_version.
    /// Never edit a released migration: append a new one instead.
    /// All timestamps are UTC unix seconds.
    /// </summary>
    internal static class Schema
    {
        public static readonly string[] Migrations =
        {
            // ---------------------------------------------------------------- v1
            @"
CREATE TABLE IF NOT EXISTS meta (
    key   TEXT PRIMARY KEY,
    value TEXT
);

CREATE TABLE IF NOT EXISTS users (
    user_id    TEXT PRIMARY KEY,
    name       TEXT,
    first_seen INTEGER,
    last_seen  INTEGER
);

-- Metadata cache of items that have been played. Kept even if the item is later
-- deleted from the library so historical statistics remain meaningful.
CREATE TABLE IF NOT EXISTS items (
    item_id         TEXT PRIMARY KEY,
    item_type       TEXT,
    name            TEXT,
    series_id       TEXT,
    series_name     TEXT,
    season_number   INTEGER,
    episode_number  INTEGER,
    album           TEXT,
    album_id        TEXT,
    artist          TEXT,
    production_year INTEGER,
    runtime_ticks   INTEGER,
    library_id      TEXT,
    library_name    TEXT,
    official_rating TEXT,
    updated_at      INTEGER
);

CREATE TABLE IF NOT EXISTS item_genres (
    item_id TEXT NOT NULL,
    genre   TEXT NOT NULL,
    PRIMARY KEY (item_id, genre)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS ix_item_genres_genre ON item_genres (genre);

CREATE TABLE IF NOT EXISTS item_people (
    item_id TEXT NOT NULL,
    person  TEXT NOT NULL,
    role    TEXT NOT NULL,
    PRIMARY KEY (item_id, role, person)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS ix_item_people_person ON item_people (role, person);

CREATE TABLE IF NOT EXISTS playback_sessions (
    id                    INTEGER PRIMARY KEY AUTOINCREMENT,
    session_key           TEXT NOT NULL UNIQUE,
    user_id               TEXT NOT NULL,
    item_id               TEXT NOT NULL,
    item_type             TEXT,
    series_id             TEXT,
    library_id            TEXT,
    started_at            INTEGER NOT NULL,
    ended_at              INTEGER,
    last_event_at         INTEGER NOT NULL,
    play_seconds          REAL NOT NULL DEFAULT 0,
    paused_seconds        REAL NOT NULL DEFAULT 0,
    start_position_ticks  INTEGER,
    position_ticks        INTEGER,
    max_position_ticks    INTEGER,
    runtime_ticks         INTEGER,
    progress_pct          REAL,
    completed             INTEGER NOT NULL DEFAULT 0,
    state                 TEXT NOT NULL DEFAULT 'active',
    end_reason            TEXT,
    pause_count           INTEGER NOT NULL DEFAULT 0,
    seek_count            INTEGER NOT NULL DEFAULT 0,
    client                TEXT,
    app_version           TEXT,
    device_name           TEXT,
    device_id             TEXT,
    play_method           TEXT,
    is_transcode          INTEGER NOT NULL DEFAULT 0,
    video_direct          INTEGER,
    audio_direct          INTEGER,
    transcode_reasons     TEXT,
    transcode_video_codec TEXT,
    transcode_audio_codec TEXT,
    transcode_container   TEXT,
    transcode_height      INTEGER,
    transcode_bitrate     INTEGER,
    hw_accel              TEXT,
    source_video_codec    TEXT,
    source_audio_codec    TEXT,
    source_container      TEXT,
    source_width          INTEGER,
    source_height         INTEGER,
    source_bitrate        INTEGER,
    video_range           TEXT
);
CREATE INDEX IF NOT EXISTS ix_ps_started   ON playback_sessions (started_at);
CREATE INDEX IF NOT EXISTS ix_ps_user      ON playback_sessions (user_id, started_at);
CREATE INDEX IF NOT EXISTS ix_ps_item      ON playback_sessions (item_id, started_at);
CREATE INDEX IF NOT EXISTS ix_ps_series    ON playback_sessions (series_id, started_at);
CREATE INDEX IF NOT EXISTS ix_ps_state     ON playback_sessions (state);

CREATE TABLE IF NOT EXISTS activity (
    id         INTEGER PRIMARY KEY AUTOINCREMENT,
    ts         INTEGER NOT NULL,
    kind       TEXT NOT NULL,
    user_id    TEXT,
    item_id    TEXT,
    item_type  TEXT,
    session_id INTEGER,
    title      TEXT,
    detail     TEXT
);
CREATE INDEX IF NOT EXISTS ix_activity_ts      ON activity (ts);
CREATE INDEX IF NOT EXISTS ix_activity_kind    ON activity (kind, ts);
CREATE INDEX IF NOT EXISTS ix_activity_user    ON activity (user_id, ts);
CREATE INDEX IF NOT EXISTS ix_activity_session ON activity (session_id);

-- Current library catalogue, maintained incrementally from library events and scheduled scans.
CREATE TABLE IF NOT EXISTS library_items (
    item_id         TEXT PRIMARY KEY,
    item_type       TEXT NOT NULL,
    name            TEXT,
    library_id      TEXT,
    library_name    TEXT,
    series_id       TEXT,
    series_name     TEXT,
    season_number   INTEGER,
    episode_number  INTEGER,
    album           TEXT,
    album_id        TEXT,
    album_artist    TEXT,
    production_year INTEGER,
    premiere_date   INTEGER,
    official_rating TEXT,
    genres          TEXT,
    runtime_ticks   INTEGER,
    size_bytes      INTEGER,
    container       TEXT,
    video_codec     TEXT,
    audio_codec     TEXT,
    width           INTEGER,
    height          INTEGER,
    video_range     TEXT,
    audio_language  TEXT,
    bitrate         INTEGER,
    date_added      INTEGER,
    played_users    INTEGER,
    scan_id         INTEGER
);
CREATE INDEX IF NOT EXISTS ix_li_type   ON library_items (item_type);
CREATE INDEX IF NOT EXISTS ix_li_series ON library_items (series_id);
CREATE INDEX IF NOT EXISTS ix_li_added  ON library_items (date_added);
CREATE INDEX IF NOT EXISTS ix_li_scan   ON library_items (scan_id);

CREATE TABLE IF NOT EXISTS library_item_genres (
    item_id TEXT NOT NULL,
    genre   TEXT NOT NULL,
    PRIMARY KEY (item_id, genre)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS ix_lig_genre ON library_item_genres (genre);

-- Point-in-time library totals, one row per day / library / item type.
CREATE TABLE IF NOT EXISTS library_snapshots (
    snapshot_day  INTEGER NOT NULL,
    library_id    TEXT NOT NULL,
    library_name  TEXT,
    item_type     TEXT NOT NULL,
    item_count    INTEGER NOT NULL,
    size_bytes    INTEGER NOT NULL,
    runtime_ticks INTEGER NOT NULL,
    taken_at      INTEGER NOT NULL,
    PRIMARY KEY (snapshot_day, library_id, item_type)
) WITHOUT ROWID;

-- Long-term roll-up of closed sessions (UTC hour granularity so any whole-hour
-- timezone can be re-bucketed). Survives raw-session retention purges.
CREATE TABLE IF NOT EXISTS hourly_aggregates (
    hour         INTEGER NOT NULL,
    user_id      TEXT NOT NULL,
    item_type    TEXT NOT NULL,
    plays        INTEGER NOT NULL,
    completed    INTEGER NOT NULL,
    play_seconds REAL NOT NULL,
    PRIMARY KEY (hour, user_id, item_type)
) WITHOUT ROWID;
",
            // ---------------------------------------------------------------- v2
            @"
-- Cached TMDb collection listings (only used when a TMDb API key is configured).
-- parts_json is MediaStats' own JSON: [{id,title,releaseDate,posterPath}].
CREATE TABLE IF NOT EXISTS tmdb_collections (
    collection_id TEXT PRIMARY KEY,
    name          TEXT,
    parts_json    TEXT,
    fetched_at    INTEGER NOT NULL
);
",
            // ---------------------------------------------------------------- v3
            @"
-- General TMDb response cache keyed by request path (movie/603, tv/1399/season/2, find/...).
-- data is MediaStats' own trimmed JSON, or NULL when TMDb has no such entry.
CREATE TABLE IF NOT EXISTS tmdb_cache (
    cache_key  TEXT PRIMARY KEY,
    data       TEXT,
    fetched_at INTEGER NOT NULL
);
DROP TABLE IF EXISTS tmdb_collections;
",
        };
    }
}
