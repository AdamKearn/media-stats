using System;

namespace MediaStats.Core.Collection
{
    /// <summary>In-memory state of a playback session currently being tracked.</summary>
    public sealed class TrackedSession
    {
        public long RowId { get; set; }

        public string Key { get; set; }

        public string ServerSessionId { get; set; }

        public string UserId { get; set; }

        public string UserName { get; set; }

        public string ItemId { get; set; }

        public string ItemType { get; set; }

        public string ItemName { get; set; }

        public string SeriesId { get; set; }

        public string SeriesName { get; set; }

        public string LibraryId { get; set; }

        public DateTime StartedAt { get; set; }

        public DateTime LastEventAt { get; set; }

        public DateTime LastPersistAt { get; set; }

        public DateTime? EndedAt { get; set; }

        public double PlaySeconds { get; set; }

        public double PausedSeconds { get; set; }

        public bool IsPaused { get; set; }

        public long? StartPositionTicks { get; set; }

        public long? PositionTicks { get; set; }

        public long? MaxPositionTicks { get; set; }

        public long? RuntimeTicks { get; set; }

        public int PauseCount { get; set; }

        public int SeekCount { get; set; }

        public bool Completed { get; set; }

        public string State { get; set; } = "active";

        public string EndReason { get; set; }

        public string Client { get; set; }

        public string AppVersion { get; set; }

        public string DeviceName { get; set; }

        public string DeviceId { get; set; }

        public string PlayMethod { get; set; }

        public bool IsTranscode { get; set; }

        public bool? VideoDirect { get; set; }

        public bool? AudioDirect { get; set; }

        public string TranscodeReasons { get; set; }

        public string TranscodeVideoCodec { get; set; }

        public string TranscodeAudioCodec { get; set; }

        public string TranscodeContainer { get; set; }

        public int? TranscodeHeight { get; set; }

        public long? TranscodeBitrate { get; set; }

        public string HardwareAcceleration { get; set; }

        public string SourceVideoCodec { get; set; }

        public string SourceAudioCodec { get; set; }

        public string SourceContainer { get; set; }

        public int? SourceWidth { get; set; }

        public int? SourceHeight { get; set; }

        public long? SourceBitrate { get; set; }

        public string VideoRange { get; set; }

        public bool Dirty { get; set; }

        public double? ProgressPct => RuntimeTicks > 0 && PositionTicks.HasValue ? Math.Min(100.0, PositionTicks.Value * 100.0 / RuntimeTicks.Value) : (double?)null;
    }
}
