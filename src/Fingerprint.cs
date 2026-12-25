using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TrackpadZones
{
    /// <summary>Decides which sensor events count as "a finger was swiped".</summary>
    public class SwipeFilter
    {
        const int UnknownFinger = unchecked((int)0x80098003); const int MinGapMs = 700;
        bool any; int last;

        /// <summary>Any readable swipe counts, whether or not the finger is enrolled. Smudged reads and repeats don't.</summary>
        public bool Accept(int status, int reject, int nowMs)
        {
            if ((status != 0 && status != UnknownFinger) || reject != 0) return false;
            if (any && unchecked(nowMs - last) < MinGapMs) return false;
            any = true; last = nowMs; return true;
        }
    }

    /// <summary>
    /// Hears fingerprint swipes that no other program is waiting for, through the Windows Biometric
    /// Framework. Sign-in and Windows Hello prompts claim the sensor first, so those never arrive here.
    /// Only learns that a finger was swiped: no fingerprint data is available to it, or kept.
    /// </summary>
    public class FingerprintReader
    {
        [DllImport("winbio.dll")] static extern int WinBioEnumBiometricUnits(uint factor, out IntPtr units, out UIntPtr count);
        [DllImport("winbio.dll")] static extern int WinBioOpenSession(uint factor, uint pool, uint flags, IntPtr units, UIntPtr count, IntPtr db, out uint session);
        [DllImport("winbio.dll")] static extern int WinBioCloseSession(uint session);
        [DllImport("winbio.dll")] static extern int WinBioRegisterEventMonitor(uint session, uint mask, Callback cb, IntPtr context);
        [DllImport("winbio.dll")] static extern int WinBioUnregisterEventMonitor(uint session);
        [DllImport("winbio.dll")] static extern int WinBioFree(IntPtr p);
        delegate void Callback(IntPtr context, int status, IntPtr ev);

        const uint Fingerprint = 8, SystemPool = 1, Swiped = 1, Identified = 2;

        readonly Func<bool> wanted; readonly Callback callback; readonly SwipeFilter filter = new SwipeFilter();
        readonly AutoResetEvent wake = new AutoResetEvent(false); volatile bool reconnect;

        /// <summary>Raised on a pool thread.</summary>
        public event Action Swipe;
        public event Action<string> StatusChanged;
        public volatile string Status = "";

        public FingerprintReader(Func<bool> isWanted) { wanted = isWanted; callback = OnEvent; } // the field keeps the callback alive

        /// <summary>Runs on its own background thread. If the sensor driver ever stalls, only this thread waits.</summary>
        public void Start() { new Thread(Run) { IsBackground = true, Name = "Fingerprint" }.Start(); }
        /// <summary>Call when the setting changed.</summary>
        public void Refresh() { wake.Set(); }
        /// <summary>Call after waking from sleep: the sensor starts over and forgets its listeners.</summary>
        public void Reconnect() { reconnect = true; wake.Set(); }

        void Run()
        {
            uint a = 0, b = 0; bool listening = false;
            while (true)
            {
                if (listening && (reconnect || !wanted())) { Close(a, Swiped); Close(b, Identified); listening = false; }
                reconnect = false;
                if (!listening)
                {
                    if (!HasSensor()) Say("No fingerprint sensor found");
                    else if (!wanted()) Say("");
                    else if (Listen(Swiped, out a) && Listen(Identified, out b)) { listening = true; Say("Listening for swipes"); }
                    else { Close(a, 0); Say("Can't use the fingerprint sensor right now. Retrying…"); }
                }
                wake.WaitOne(listening || !wanted() ? Timeout.Infinite : 15000);
            }
        }

        void Say(string s) { if (Status == s) return; Status = s; var h = StatusChanged; if (h != null) h(s); }

        static bool HasSensor()
        {
            IntPtr p; UIntPtr n;
            try { if (WinBioEnumBiometricUnits(Fingerprint, out p, out n) != 0) return false; }
            catch (DllNotFoundException) { return false; }
            WinBioFree(p); return n.ToUInt64() > 0;
        }

        // One listener is allowed per session, hence two sessions.
        bool Listen(uint mask, out uint session)
        {
            if (WinBioOpenSession(Fingerprint, SystemPool, 0, IntPtr.Zero, UIntPtr.Zero, IntPtr.Zero, out session) != 0) { session = 0; return false; }
            if (WinBioRegisterEventMonitor(session, mask, callback, IntPtr.Zero) == 0) return true;
            WinBioCloseSession(session); session = 0; return false;
        }
        static void Close(uint session, uint mask) { if (session == 0) return; WinBioUnregisterEventMonitor(session); WinBioCloseSession(session); }

        void OnEvent(IntPtr context, int status, IntPtr ev)
        {
            if (ev == IntPtr.Zero) { if (status != 0) ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(3000); Reconnect(); }); return; } // listener ended, e.g. sensor reset
            // Layout: type, then either {unit, reject} or {unit, identity[76], finger, reject}.
            uint type = (uint)Marshal.ReadInt32(ev); int reject = Marshal.ReadInt32(ev, type == Identified ? 88 : 8);
            WinBioFree(ev);
            bool ok; lock (filter) ok = (type == Swiped || type == Identified) && filter.Accept(status, reject, Environment.TickCount);
            if (ok && wanted()) ThreadPool.QueueUserWorkItem(delegate { var h = Swipe; if (h != null) h(); });
        }
    }
}
