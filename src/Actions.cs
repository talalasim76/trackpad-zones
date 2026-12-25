using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace TrackpadZones
{
    /// <summary>What the gesture engine can ask the computer to do. An interface so tests can use a fake.</summary>
    public interface IActions
    {
        double GetLevel(SlideAction a);          // 0..1, or -1 if unavailable
        void SetLevel(SlideAction a, double v);  // 0..1. For Seek this only previews; Commit does it.
        void Commit(SlideAction a, double v);    // the finger lifted after a Seek slide
        void Step(SlideAction a, int direction); // ArrowKeys / Tracks
        void Tap(TapAction a);
        void Open(string target, string name);
    }

    public class SystemActions : IActions
    {
        /// <summary>Raised with (label, level, text). Level is -1 when there is no bar; text replaces the percentage. May fire on any thread.</summary>
        public event Action<string, double, string> Shown;
        void Show(string label, double level, string text = null) { var h = Shown; if (h != null) h(label, level, text); }
        Media.Track track; // being scrubbed
        readonly object skipping = new object();

        public double GetLevel(SlideAction a)
        {
            if (a == SlideAction.Volume) return Audio.Get();
            if (a == SlideAction.Brightness) return Brightness.Get();
            if (a == SlideAction.Seek)
            {
                track = Media.Current();
                if (track == null) { Show("Nothing to seek", -1); return -1; }
                return (track.Position - track.Start) / track.Length;
            }
            return -1;
        }

        public void SetLevel(SlideAction a, double v)
        {
            v = Math.Max(0, Math.Min(1, v));
            if (a == SlideAction.Volume) { Audio.Set(v); Show("Volume", v); }
            else if (a == SlideAction.Brightness) { Brightness.Set(v); Show("Brightness", v); }
            else if (a == SlideAction.Seek && track != null) Show("Seek", v, Times(track, v * track.Length));
        }

        public void Commit(SlideAction a, double v)
        {
            var t = track; track = null; if (a != SlideAction.Seek || t == null) return;
            Run(() => { if (!Media.SeekTo(t, t.Start + v * t.Length)) Show("This player can't seek", -1); });
        }

        void Skip(double seconds)
        {
            Run(() =>
            {
                var t = Media.Current(); if (t == null) { Show("Nothing to seek", -1); return; }
                double to = Math.Max(t.Start, Math.Min(t.End - 0.5, t.Position + seconds));
                if (Media.SeekTo(t, to)) Show(seconds > 0 ? "Forward 5 s" : "Back 5 s", (to - t.Start) / t.Length, Times(t, to - t.Start));
                else Show("This player can't seek", -1);
            });
        }

        // Players can be slow to answer, so never on the trackpad thread. One at a time, so quick taps add up.
        void Run(Action a) { ThreadPool.QueueUserWorkItem(delegate { lock (skipping) a(); }); }
        static string Times(Media.Track t, double at) { return Media.Clock(at) + " / " + Media.Clock(t.Length); }

        public void Step(SlideAction a, int dir)
        {
            if (a == SlideAction.ArrowKeys) { Keys(dir > 0 ? VK_RIGHT : VK_LEFT); Show(dir > 0 ? "Forward" : "Back", -1); }
            else if (a == SlideAction.Tracks) Tap(dir > 0 ? TapAction.NextTrack : TapAction.PreviousTrack);
        }

        public void Tap(TapAction a)
        {
            switch (a)
            {
                case TapAction.PlayPause: Keys(0xB3); Show("Play / pause", -1); break;
                case TapAction.NextTrack: Keys(0xB0); Show("Next track", -1); break;
                case TapAction.PreviousTrack: Keys(0xB1); Show("Previous track", -1); break;
                case TapAction.Mute:
                    bool muted = Audio.ToggleMute();
                    Show(muted ? "Muted" : "Volume", muted ? 0 : Audio.Get()); break;
                case TapAction.VolumeUp: Nudge(SlideAction.Volume, 0.05); break;
                case TapAction.VolumeDown: Nudge(SlideAction.Volume, -0.05); break;
                case TapAction.BrightnessUp: Nudge(SlideAction.Brightness, 0.10); break;
                case TapAction.BrightnessDown: Nudge(SlideAction.Brightness, -0.10); break;
                case TapAction.ShowDesktop: Keys(VK_LWIN, 0x44); break;
                case TapAction.TaskView: Keys(VK_LWIN, 0x09); break;
                case TapAction.Back5: Skip(-5); break;
                case TapAction.MicMute: Run(() => Show(Microphones.Toggle(), -1)); break;
                case TapAction.Forward5: Skip(5); break;
                case TapAction.LockScreen: LockWorkStation(); break;
            }
        }

        public void Open(string target, string name)
        {
            if (string.IsNullOrEmpty(target)) { Show("No app chosen for this zone", -1); return; }
            Show("Opening " + name, -1);
            Launcher.Open(target, why => Show("Couldn't open " + name, -1));
        }

        void Nudge(SlideAction a, double by) { double v = GetLevel(a); if (v >= 0) SetLevel(a, v + by); }

        // ---- keyboard -------------------------------------------------------------------------
        const byte VK_LEFT = 0x25, VK_RIGHT = 0x27, VK_LWIN = 0x5B;
        const uint KEYEVENTF_EXTENDEDKEY = 1, KEYEVENTF_KEYUP = 2;
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool LockWorkStation();

        static uint Ext(byte vk) { return vk == 0x44 || vk == 0x09 ? 0u : KEYEVENTF_EXTENDEDKEY; }
        static void Keys(params byte[] vks)
        {
            for (int i = 0; i < vks.Length; i++) keybd_event(vks[i], 0, Ext(vks[i]), UIntPtr.Zero);
            for (int i = vks.Length - 1; i >= 0; i--) keybd_event(vks[i], 0, Ext(vks[i]) | KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
    }

    /// <summary>Master volume of whichever output device is the current default (Windows Core Audio).</summary>
    public static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int n);
            [PreserveSig] int Item(int i, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
            [PreserveSig] int GetChannelCount(out int c);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            [PreserveSig] int SetChannelVolumeLevel(int c, float db, IntPtr ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(int c, float v, IntPtr ctx);
            [PreserveSig] int GetChannelVolumeLevel(int c, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(int c, out float v);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }

        class Mic : IMic
        {
            readonly IAudioEndpointVolume v; public string Id { get; private set; }
            public Mic(string id, IAudioEndpointVolume volume) { Id = id; v = volume; }
            public bool Muted { get { bool m; return v.GetMute(out m) == 0 && m; } set { v.SetMute(value, IntPtr.Zero); } }
        }

        /// <summary>Every active recording device, and the id of the one Windows uses by default.</summary>
        public static List<IMic> Mics(out string defaultId)
        {
            var list = new List<IMic>(); defaultId = null; IMMDevice dev; IMMDeviceCollection all; int n;
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (en.GetDefaultAudioEndpoint(1, 0, out dev) == 0) dev.GetId(out defaultId);
            if (en.EnumAudioEndpoints(1, 1, out all) != 0 || all.GetCount(out n) != 0) return list;
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            for (int i = 0; i < n; i++)
            {
                string id; object o;
                if (all.Item(i, out dev) == 0 && dev.GetId(out id) == 0 && dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0) list.Add(new Mic(id, (IAudioEndpointVolume)o));
            }
            return list;
        }

        static IAudioEndpointVolume Open()
        {
            IMMDevice dev; object o;
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0) return null;
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            return dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0 ? (IAudioEndpointVolume)o : null;
        }

        public static double Get()
        {
            var v = Open(); float f;
            return v != null && v.GetMasterVolumeLevelScalar(out f) == 0 ? f : -1;
        }
        public static void Set(double level)
        {
            var v = Open(); if (v == null) return;
            v.SetMasterVolumeLevelScalar((float)level, IntPtr.Zero);
            bool m; if (level > 0 && v.GetMute(out m) == 0 && m) v.SetMute(false, IntPtr.Zero);
        }
        public static bool IsMuted() { var v = Open(); bool m; return v != null && v.GetMute(out m) == 0 && m; }
        public static bool ToggleMute()
        {
            var v = Open(); bool m;
            if (v == null || v.GetMute(out m) != 0) return false;
            v.SetMute(!m, IntPtr.Zero); return !m;
        }
    }

    public interface IMic { string Id { get; } bool Muted { get; set; } }

    /// <summary>
    /// One switch for all microphones. An app can be listening to any of them, so muting only the default
    /// could leave you audible while the screen says muted.
    /// </summary>
    public static class Microphones
    {
        static readonly HashSet<string> mutedByUs = new HashSet<string>();

        public static string Toggle()
        {
            string def; string said = Toggle(Audio.Mics(out def), def, mutedByUs);
            if (said != Muted) return said;
            // Never claim "muted" on our own word: ask Windows again once the change has settled (a few ms).
            Thread.Sleep(80);
            foreach (var m in Audio.Mics(out def)) if (!m.Muted) return StillLive;
            return said;
        }
        const string Muted = "Microphone muted", StillLive = "Couldn't mute every microphone!";

        /// <summary>Returns the message to show. Follows the default mic, so it agrees with the laptop's own mute key.</summary>
        public static string Toggle(IList<IMic> mics, string defaultId, HashSet<string> ours)
        {
            if (mics.Count == 0) return "No microphone found";
            IMic main = mics[0]; foreach (var m in mics) if (m.Id == defaultId) main = m;
            if (!main.Muted)
            {
                ours.Clear(); bool all = true;
                foreach (var m in mics) if (!m.Muted) { m.Muted = true; if (m.Muted) ours.Add(m.Id); else all = false; }
                return all ? Muted : StillLive;
            }
            // Leave alone any mic that was already muted before us. If we don't know (muted by a key, or the
            // app restarted since), turn them all on.
            foreach (var m in mics) if (ours.Count == 0 || ours.Contains(m.Id) || m == main) m.Muted = false;
            ours.Clear();
            return main.Muted ? "Couldn't unmute the microphone" : "Microphone on";
        }
    }

    /// <summary>
    /// Built-in screen brightness through WMI. Writes can take tens of milliseconds, so they run on
    /// their own thread and only the newest value is sent: fast slides never queue up.
    /// </summary>
    public static class Brightness
    {
        static readonly object gate = new object();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static int pending = -1, last = -1;
        static DateTime lastSet;
        static Thread worker;

        public static double Get()
        {
            lock (gate) if (last >= 0 && (DateTime.UtcNow - lastSet).TotalSeconds < 1.5) return last / 100.0;
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                    foreach (ManagementObject o in s.Get()) using (o) return Convert.ToInt32(o["CurrentBrightness"]) / 100.0;
            }
            catch (ManagementException) { }
            catch (COMException) { }
            return -1;
        }

        public static void Set(double level)
        {
            int pct = (int)Math.Round(level * 100);
            lock (gate)
            {
                if (pct == last && (DateTime.UtcNow - lastSet).TotalSeconds < 1.5) return;
                pending = last = pct; lastSet = DateTime.UtcNow;
                if (worker == null) { worker = new Thread(Work) { IsBackground = true, Name = "Brightness" }; worker.Start(); }
            }
            wake.Set();
        }

        static void Work()
        {
            while (true)
            {
                wake.WaitOne();
                int v; lock (gate) { v = pending; pending = -1; }
                if (v < 0) continue;
                try
                {
                    using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                        foreach (ManagementObject o in s.Get()) using (o) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)v });
                }
                catch (ManagementException) { }
                catch (COMException) { }
            }
        }
    }
}
