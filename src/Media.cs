using System;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;

namespace TrackpadZones
{
    using Manager = GlobalSystemMediaTransportControlsSessionManager;
    using Session = GlobalSystemMediaTransportControlsSession;

    /// <summary>
    /// Position in whatever is playing, through Windows' own media controls. Works for background players
    /// and browser videos, as long as the player tells Windows it can seek.
    /// </summary>
    public static class Media
    {
        /// <summary>What was playing when a gesture began.</summary>
        public class Track
        {
            internal Session Session; public string App;
            public double Position, Start, End; // seconds
            public double Length { get { return End - Start; } }
        }

        static readonly object gate = new object();
        static Manager manager;
        // Players report their position rarely. After our own seek, trust our number until they catch up.
        static string soughtApp; static double soughtEnd, soughtTo; static DateTimeOffset soughtAt;

        // Blocks briefly for a Windows async call. A player that doesn't answer in time counts as "no".
        static T Wait<T>(IAsyncOperation<T> op)
        {
            for (int waited = 0; op.Status == AsyncStatus.Started && waited < 1500; waited += 5) Thread.Sleep(5);
            return op.Status == AsyncStatus.Completed ? op.GetResults() : default(T);
        }

        /// <summary>The playing track, or else the paused one Windows considers current. Null if nothing can seek.</summary>
        public static Track Current()
        {
            lock (gate)
                for (int attempt = 0; attempt < 2; attempt++)
                    try
                    {
                        if (manager == null) manager = Wait(Manager.RequestAsync());
                        if (manager == null) return null;
                        var main = manager.GetCurrentSession();
                        Track best = Read(main, true);
                        if (best != null) return best;
                        foreach (var s in manager.GetSessions()) if ((best = Read(s, true)) != null) return best;
                        return Read(main, false);
                    }
                    // Windows reports a restarted media service or a player that just closed in many different
                    // ways. None may take the app down: reconnect once, then give up.
                    catch (Exception) { manager = null; }
            return null;
        }

        static Track Read(Session s, bool playingOnly)
        {
            if (s == null) return null;
            var info = s.GetPlaybackInfo(); var line = s.GetTimelineProperties();
            if (info == null || line == null || info.Controls == null || !info.Controls.IsPlaybackPositionEnabled) return null;
            bool playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            if (playingOnly && !playing) return null;
            var t = new Track { Session = s, App = s.SourceAppUserModelId, Start = line.StartTime.TotalSeconds, End = line.EndTime.TotalSeconds };
            if (t.Length < 1) return null; // live streams have no length

            double pos = line.Position.TotalSeconds; var at = line.LastUpdatedTime;
            if (soughtApp == t.App && Math.Abs(soughtEnd - t.End) < 0.5 && soughtAt > at) { pos = soughtTo; at = soughtAt; }
            double rate = info.PlaybackRate ?? 1;
            t.Position = Live(pos, at, DateTimeOffset.Now, playing ? rate : 0, t.Start, t.End);
            return t;
        }

        /// <summary>Where playback is now, given a position that was correct at some earlier time.</summary>
        public static double Live(double pos, DateTimeOffset at, DateTimeOffset now, double rate, double start, double end)
        {
            double age = (now - at).TotalSeconds;
            if (age > 0 && age < 86400) pos += age * rate; // an unset timestamp is centuries old: ignore it
            return Math.Max(start, Math.Min(end, pos));
        }

        /// <summary>Jumps to a time in the same track. Does nothing if the track has changed since.</summary>
        public static bool SeekTo(Track t, double seconds)
        {
            lock (gate)
                try
                {
                    if (Math.Abs(t.Session.GetTimelineProperties().EndTime.TotalSeconds - t.End) > 0.5) return false;
                    seconds = Math.Max(t.Start, Math.Min(t.End - 0.5, seconds)); // the very end would skip to the next song
                    if (!Wait(t.Session.TryChangePlaybackPositionAsync((long)(seconds * TimeSpan.TicksPerSecond)))) return false;
                    soughtApp = t.App; soughtEnd = t.End; soughtTo = seconds; soughtAt = DateTimeOffset.Now;
                    return true;
                }
                catch (Exception) { manager = null; return false; } // player closed meanwhile
        }

        public static string Clock(double s)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(s)));
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }
    }
}
