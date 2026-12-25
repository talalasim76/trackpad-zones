using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TrackpadZones
{
    // Interfaces as published in the type library inside the Synaptics driver's SynCOM.dll.
    [ComImport, Guid("41320763-f0ec-4b7f-9a2e-b4da92c80fe7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISynAPI
    {
        [PreserveSig] int Initialize();
        [PreserveSig] int FindDevice(int connection, int type, ref int handle);
        [PreserveSig] int CreateDevice(int handle, out ISynDevice device);
    }
    [ComImport, Guid("e7d5f8ac-866c-4c8c-af5f-f28de4918647"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISynDevice
    {
        [PreserveSig] int GetProperty(int id, ref int v);
        [PreserveSig] int GetBooleanProperty(int id, ref int v);
        [PreserveSig] int GetStringProperty(int id, IntPtr buffer, ref int len);
        [PreserveSig] int SetProperty(int id, int v);
        [PreserveSig] int SetEventNotification(IntPtr handle);
        [PreserveSig] int CreatePacket(out ISynPacket p);
        [PreserveSig] int LoadPacket(ISynPacket p);
        [PreserveSig] int ForceMotion(int dx, int dy, int buttons);
        [PreserveSig] int ForcePacket(ISynPacket p);
        [PreserveSig] int Acquire(int flags);
        [PreserveSig] int Unacquire();
    }
    [ComImport, Guid("bf9d398b-f631-44b4-8ec0-d3fb3e388b62"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISynPacket { [PreserveSig] int GetProperty(int id, ref int v); }

    /// <summary>
    /// Reads finger positions from the Synaptics driver on a background thread, feeds the engine, and
    /// takes the trackpad for itself only while a zone owns the finger, so the cursor stays put.
    /// </summary>
    public class TouchReader : IDisposable
    {
        public const string Connected = "Trackpad connected";
        const int DeviceTouchpad = 2; const int NotInstalled = unchecked((int)0x80040154); // REGDB_E_CLASSNOTREG
        readonly Engine engine; readonly Func<Config> config;
        readonly AutoResetEvent packetReady = new AutoResetEvent(false);
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        volatile bool restart; Thread thread;

        /// <summary>Raised on the reader thread.</summary>
        public event Action<TouchFrame, Zone> Touched;
        public event Action<string> StatusChanged;
        public double Aspect { get { return engine.Aspect; } }

        public TouchReader(Engine e, Func<Config> c) { engine = e; config = c; }
        public void Start() { thread = new Thread(Run) { IsBackground = true, Name = "Touch" }; thread.SetApartmentState(ApartmentState.MTA); thread.Start(); }
        /// <summary>Reconnects to the driver, e.g. after the laptop wakes from sleep.</summary>
        public void Restart() { restart = true; packetReady.Set(); }
        public void Dispose() { stop.Set(); if (thread != null) thread.Join(1500); }

        void Status(string s) { var h = StatusChanged; if (h != null) h(s); }

        void Run()
        {
            while (!stop.WaitOne(0))
            {
                restart = false;
                try { Session(); }
                catch (COMException x) { Status(x.ErrorCode == NotInstalled ? "This PC has no Synaptics trackpad driver" : "Can't reach the Synaptics trackpad driver. Retrying…"); }
                catch (InvalidCastException) { Status("Can't reach the Synaptics trackpad driver. Retrying…"); }
                engine.Reset();
                if (!restart && stop.WaitOne(3000)) return;
            }
        }

        void Session()
        {
            var type = Type.GetTypeFromCLSID(new Guid("9C042297-D1CD-4F0D-B1AB-9F48AD6A6DFF"));
            var api = (ISynAPI)Activator.CreateInstance(type);
            ISynDevice dev = null; ISynPacket packet; int handle = -1; var hold = new Hold();
            try
            {
                if (api.Initialize() != 0 || api.FindDevice(0, DeviceTouchpad, ref handle) != 0 || api.CreateDevice(handle, out dev) != 0 || dev.CreatePacket(out packet) != 0)
                { Status("No Synaptics trackpad found. Retrying…"); return; }
                var decoder = new PacketDecoder(dev);
                engine.Aspect = decoder.Aspect;
                if (dev.SetEventNotification(packetReady.SafeWaitHandle.DangerousGetHandle()) != 0) { Status("The trackpad driver refused access. Retrying…"); return; }
                Status(Connected);

                var waits = new WaitHandle[] { stop, packetReady };
                while (true)
                {
                    int w = WaitHandle.WaitAny(waits, hold.On ? (engine.Captured ? 1000 : Hold.LingerMs) : Timeout.Infinite);
                    if (w == 0 || restart) return;
                    if (w == WaitHandle.WaitTimeout) engine.Reset(); // packets stopped mid-gesture: never leave the cursor stuck
                    while (w == 1 && dev.LoadPacket(packet) == 0)
                    {
                        var f = decoder.Read(packet); var c = config();
                        if (c.Enabled) engine.Frame(f, c.Zones); else engine.Reset();
                        hold.Update(dev, engine.Captured, f.Fingers > 0);
                        var h = Touched; if (h != null) h(f, engine.ActiveZone);
                    }
                    if (w == WaitHandle.WaitTimeout) hold.Release(dev);
                }
            }
            finally
            {
                if (dev != null) { dev.Unacquire(); dev.SetEventNotification(IntPtr.Zero); Marshal.FinalReleaseComObject(dev); }
                Marshal.FinalReleaseComObject(api);
            }
        }

        /// <summary>
        /// Exclusive use of the trackpad. After a tap the driver still reports a click for a moment, so the
        /// hold lasts slightly past the lift; a new touch elsewhere ends it at once.
        /// </summary>
        class Hold
        {
            public const int LingerMs = 300;
            public bool On; int lifted; bool down;

            public void Update(ISynDevice dev, bool captured, bool finger)
            {
                if (captured) { if (!On) On = dev.Acquire(0) == 0; down = true; return; }
                if (!On) return;
                if (finger) { Release(dev); return; } // given back to normal use
                if (down) { down = false; lifted = Environment.TickCount; }
                else if (unchecked(Environment.TickCount - lifted) >= LingerMs) Release(dev);
            }
            public void Release(ISynDevice dev) { if (On) dev.Unacquire(); On = false; down = false; }
        }
    }
}
