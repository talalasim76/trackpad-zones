using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace TrackpadZones
{
    public enum SlideAction { None, Volume, Brightness, Seek, Tracks, ArrowKeys }
    public enum TapAction { None, PlayPause, NextTrack, PreviousTrack, Mute, VolumeUp, VolumeDown, BrightnessUp, BrightnessDown, ShowDesktop, TaskView, LockScreen, OpenApp, Back5, Forward5, MicMute }
    public enum SlideAxis { Vertical, Horizontal }

    /// <summary>A rectangle on the trackpad. Coordinates are fractions (0..1) from the top-left corner.</summary>
    public class Zone
    {
        public string Name = "Zone";
        public double X, Y, W = 0.2, H = 0.2;
        public SlideAction Slide = SlideAction.None;
        public SlideAxis Axis = SlideAxis.Vertical;
        public TapAction Tap = TapAction.None;
        /// <summary>Taps on the first and last quarter of the zone (left/right, or bottom/top). None = same as Tap.</summary>
        public TapAction StartTap = TapAction.None, EndTap = TapAction.None;
        /// <summary>1.0 means sliding across the whole trackpad covers the full 0-100% range.</summary>
        public double Sensitivity = 1.0;
        /// <summary>Slide up to 3x faster when the finger presses firmly.</summary>
        public bool Pressure;
        /// <summary>What TapAction.OpenApp opens: an app, file or web address.</summary>
        public string AppTarget = "", AppName = "";

        public Zone() { }
        public Zone(string name, double x, double y, double w, double h, SlideAction slide, SlideAxis axis, TapAction tap)
        { Name = name; X = x; Y = y; W = w; H = h; Slide = slide; Axis = axis; Tap = tap; }

        public bool Contains(double x, double y) { return x >= X && x <= X + W && y >= Y && y <= Y + H; }
        [XmlIgnore] public bool HasAction { get { return Slide != SlideAction.None || Tap != TapAction.None || HasEnds; } }
        [XmlIgnore] public bool HasEnds { get { return StartTap != TapAction.None || EndTap != TapAction.None; } }
        public const double EndSize = 0.25;

        /// <summary>The action for a tap at this spot.</summary>
        public TapAction TapAt(double x, double y)
        {
            double along = Axis == SlideAxis.Vertical ? 1 - (y - Y) / H : (x - X) / W;
            if (along < EndSize && StartTap != TapAction.None) return StartTap;
            if (along > 1 - EndSize && EndTap != TapAction.None) return EndTap;
            return Tap;
        }
    }

    public class Config
    {
        const int Latest = 2;
        public int Version; // absent (0) in files from before zones had ends
        public bool Enabled = true;
        public bool ShowOverlay = true;
        /// <summary>What swiping any finger on the fingerprint sensor does.</summary>
        public TapAction FingerSwipe = TapAction.PlayPause;
        public string FingerAppTarget = "", FingerAppName = "";
        public List<Zone> Zones = new List<Zone>();

        /// <summary>Kept beside the program, so the whole folder can be moved or deleted as one.</summary>
        public static string DefaultPath
        { get { return PathFor(AppDomain.CurrentDomain.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)); } }

        /// <summary>
        /// A settings.xml beside the program wins (portable use). Otherwise settings live in the user's
        /// profile, so moving the program or downloading a newer one keeps them.
        /// </summary>
        public static string PathFor(string programFolder, string appData)
        {
            string beside = Path.Combine(programFolder, "settings.xml");
            return File.Exists(beside) ? beside : Path.Combine(appData, "TrackpadZones", "settings.xml");
        }

        public static List<Zone> DefaultZones()
        {
            return new List<Zone> {
                // Full height: real edge slides start right in the corners.
                new Zone("Brightness",   0.00, 0.00, 0.10, 1.00, SlideAction.Brightness, SlideAxis.Vertical, TapAction.None),
                new Zone("Volume",       0.90, 0.00, 0.10, 1.00, SlideAction.Volume,     SlideAxis.Vertical, TapAction.None),
                new Zone("Previous",     0.13, 0.00, 0.21, 0.26, SlideAction.None, SlideAxis.Horizontal, TapAction.PreviousTrack),
                new Zone("Play / pause", 0.38, 0.00, 0.24, 0.26, SlideAction.None, SlideAxis.Horizontal, TapAction.PlayPause),
                new Zone("Next",         0.66, 0.00, 0.21, 0.26, SlideAction.None, SlideAxis.Horizontal, TapAction.NextTrack),
            };
        }

        public static Config Load(string path)
        {
            try
            {
                if (File.Exists(path))
                    using (var s = File.OpenRead(path))
                    {
                        var c = (Config)new XmlSerializer(typeof(Config)).Deserialize(s);
                        foreach (var z in c.Zones)
                        {
                            Clamp(z);
                            if (c.Version < 2 && z.Slide == SlideAction.Seek && !z.HasEnds) { z.StartTap = TapAction.Back5; z.EndTap = TapAction.Forward5; }
                        }
                        c.Version = Latest;
                        return c;
                    }
            }
            catch (Exception)
            {
                // Unreadable settings: keep the bad file for reference and start from defaults.
                try { File.Copy(path, path + ".bad", true); } catch (Exception) { }
            }
            return new Config { Version = Latest, Zones = DefaultZones() };
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string tmp = path + ".tmp";
            using (var s = File.Create(tmp)) new XmlSerializer(typeof(Config)).Serialize(s, this);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        public static void Clamp(Zone z)
        {
            z.W = Range(z.W, 0.05, 1); z.H = Range(z.H, 0.05, 1);
            z.X = Range(z.X, 0, 1 - z.W); z.Y = Range(z.Y, 0, 1 - z.H);
            z.Sensitivity = Range(z.Sensitivity, 0.25, 4);
        }

        static double Range(double v, double lo, double hi)
        { return double.IsNaN(v) ? lo : Math.Max(lo, Math.Min(hi, v)); }
    }
}
