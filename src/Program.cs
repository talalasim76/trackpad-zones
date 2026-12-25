using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Trackpad Zones")]
[assembly: System.Reflection.AssemblyProduct("Trackpad Zones")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace TrackpadZones
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, "TrackpadZones.SingleInstance", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "TrackpadZones.ShowSettings"))
            {
                if (!first) { show.Set(); return; } // already running: just open its settings
                SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                using (var app = new TrayApp(show, args.Length > 0 && args[0] == "/settings")) Application.Run(app);
                GC.KeepAlive(mutex);
            }
        }
    }

    class HotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        public event Action Pressed; public readonly bool Registered;
        public HotkeyWindow() { CreateHandle(new CreateParams()); Registered = RegisterHotKey(Handle, 1, 0x4003, 0x54); } // Ctrl+Alt+T, no repeat
        protected override void WndProc(ref Message m) { if (m.Msg == 0x312 && Pressed != null) Pressed(); base.WndProc(ref m); }
        public void Dispose() { if (Registered) UnregisterHotKey(Handle, 1); DestroyHandle(); }
    }

    class TrayApp : ApplicationContext
    {
        readonly Config cfg; readonly string path = Config.DefaultPath;
        readonly NotifyIcon tray = new NotifyIcon(); readonly Icon iconOn = Theme.TrayIcon(true), iconOff = Theme.TrayIcon(false);
        readonly Overlay overlay = new Overlay(); readonly HotkeyWindow hotkey = new HotkeyWindow();
        readonly TouchReader reader; readonly FingerprintReader finger; volatile bool locked; readonly MenuItem toggle; readonly RegisteredWaitHandle showWait;
        readonly System.Windows.Forms.Timer save = new System.Windows.Forms.Timer { Interval = 400 };
        SettingsForm settings; string status = "Connecting to the trackpad…"; bool fingerShown; int lastShown;

        public TrayApp(EventWaitHandle show, bool openSettings)
        {
            cfg = Config.Load(path);
            var force = overlay.Handle; // create it now so other threads can post to it

            var actions = new SystemActions();
            actions.Shown += (label, level, text) => Post(() => { if (cfg.ShowOverlay) overlay.Display(label, level, text); });
            reader = new TouchReader(new Engine(actions), () => cfg);
            reader.StatusChanged += s => Post(() => { status = s; if (settings != null) settings.ShowStatus(StatusLine()); });
            reader.Touched += OnTouch;

            // Not while the PC is locked: a swipe there is someone signing in.
            finger = new FingerprintReader(() => cfg.Enabled && !locked && cfg.FingerSwipe != TapAction.None);
            finger.Swipe += () =>
            {
                if (cfg.FingerSwipe == TapAction.OpenApp) actions.Open(cfg.FingerAppTarget, cfg.FingerAppName);
                else actions.Tap(cfg.FingerSwipe);
            };
            finger.StatusChanged += s => Post(() => { if (settings != null) settings.ShowFingerStatus(s); });
            SystemEvents.SessionSwitch += OnSession;

            string keys = hotkey.Registered ? "\tCtrl+Alt+T" : "";
            toggle = new MenuItem("Gestures on" + keys, delegate { SetEnabled(!cfg.Enabled); });
            tray.ContextMenu = new ContextMenu(new[] { toggle, new MenuItem("Settings…", delegate { OpenSettings(); }), new MenuItem("-"), new MenuItem("Exit", delegate { ExitThread(); }) });
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) SetEnabled(!cfg.Enabled); };
            hotkey.Pressed += () => SetEnabled(!cfg.Enabled);
            save.Tick += delegate { save.Stop(); Save(); };
            SystemEvents.PowerModeChanged += OnPower;
            showWait = ThreadPool.RegisterWaitForSingleObject(show, (o, t) => Post(OpenSettings), null, -1, false);

            Refresh(); tray.Visible = true; reader.Start(); finger.Start();
            if (openSettings || !System.IO.File.Exists(path)) { Save(); OpenSettings(); }
        }

        void Post(Action a) { try { if (overlay.IsHandleCreated) overlay.BeginInvoke(a); } catch (InvalidOperationException) { } }
        void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) { reader.Restart(); finger.Reconnect(); } }
        void OnSession(object s, SessionSwitchEventArgs e)
        { if (e.Reason == SessionSwitchReason.SessionLock) locked = true; else if (e.Reason == SessionSwitchReason.SessionUnlock) locked = false; else return; finger.Refresh(); }
        string StatusLine() { return status != TouchReader.Connected ? status : status + (hotkey.Registered ? "   ·   Ctrl+Alt+T: on / off" : "   ·   Ctrl+Alt+T is taken"); }

        // Called ~100 times a second on the reader thread, also with no finger down. Only the settings
        // window needs it, so redraw at most ~30 times a second, but always show a lift.
        void OnTouch(TouchFrame f, Zone active)
        {
            if (settings == null) { fingerShown = false; return; }
            bool finger = f.Fingers > 0; int now = Environment.TickCount;
            if (!finger && !fingerShown) return;
            if (finger && fingerShown && unchecked(now - lastShown) < 33) return;
            fingerShown = finger; lastShown = now;
            Post(() => { if (settings != null) settings.ShowTouch(f, active, reader.Aspect); });
        }

        void SetEnabled(bool on)
        {
            if (cfg.Enabled == on) return;
            cfg.Enabled = on; Refresh(); finger.Refresh(); save.Stop(); save.Start();
            if (settings != null) settings.ShowEnabled(on);
            overlay.Display(on ? "Trackpad zones on" : "Trackpad zones off", -1);
        }
        void Refresh() { toggle.Checked = cfg.Enabled; tray.Icon = cfg.Enabled ? iconOn : iconOff; tray.Text = "Trackpad Zones: " + (cfg.Enabled ? "on" : "off"); }

        void Save()
        {
            try { cfg.Save(path); }
            catch (System.IO.IOException x) { status = "Couldn't save settings: " + x.Message; }
            catch (UnauthorizedAccessException x) { status = "Couldn't save settings: " + x.Message; }
            if (settings != null) settings.ShowStatus(StatusLine());
        }

        void OpenSettings()
        {
            if (settings == null)
            {
                settings = new SettingsForm(cfg, () => { save.Stop(); save.Start(); finger.Refresh(); }, SetEnabled);
                settings.FormClosed += delegate { settings = null; };
                settings.ShowStatus(StatusLine()); settings.ShowFingerStatus(finger.Status);
                settings.Show();
            }
            if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
            settings.Activate();
        }

        protected override void ExitThreadCore()
        {
            tray.Visible = false; SystemEvents.PowerModeChanged -= OnPower; SystemEvents.SessionSwitch -= OnSession; showWait.Unregister(null);
            if (save.Enabled) { save.Stop(); Save(); }
            reader.Dispose(); hotkey.Dispose(); tray.Dispose();
            base.ExitThreadCore();
        }
    }
}
