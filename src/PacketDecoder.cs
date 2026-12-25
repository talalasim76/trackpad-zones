using System;

namespace TrackpadZones
{
    /// <summary>
    /// Turns a raw driver packet into a TouchFrame. Synaptics' header isn't public, so these field numbers
    /// were identified by recording known touches on a ThinkPad L440 (driver 19.0.17.135).
    /// </summary>
    class PacketDecoder
    {
        const int Base = 0x10000000;
        // Device: coordinate limits, and units per inch in each direction.
        const int XLow = Base + 0x115, YLow = Base + 0x116, XHigh = Base + 0x117, YHigh = Base + 0x118, XRes = Base + 0x113, YRes = Base + 0x114;
        // Packet: Y grows upwards. Pressure is 0 when no finger is down.
        const int X = Base + 0x304, Y = Base + 0x305, Pressure = Base + 0x306;
        const int Buttons = Base + 0x314;     // low 16 bits: pad physically pressed. High bits: driver's tap-to-click.
        const int FingerCount = Base + 0x315; // low byte

        readonly double x0, y0, w, h;
        public readonly double Aspect = 1.45;

        public PacketDecoder(ISynDevice d)
        {
            x0 = Get(d, XLow, 1024); y0 = Get(d, YLow, 1024);
            w = Get(d, XHigh, 5888) - x0; h = Get(d, YHigh, 4864) - y0;
            if (w < 100 || h < 100) { x0 = y0 = 1024; w = 4864; h = 3840; }
            double rx = Get(d, XRes, 0), ry = Get(d, YRes, 0);
            if (rx > 0 && ry > 0) { double a = (w / rx) / (h / ry); if (a > 0.8 && a < 3) Aspect = a; }
        }

        static double Get(ISynDevice d, int id, int fallback) { int v = 0; return d.GetProperty(id, ref v) == 0 ? v : fallback; }
        static int Get(ISynPacket p, int id) { int v = 0; return p.GetProperty(id, ref v) == 0 ? v : 0; }

        public TouchFrame Read(ISynPacket p)
        { return Decode(Environment.TickCount & int.MaxValue, Get(p, X), Get(p, Y), Get(p, Pressure), Get(p, Buttons), Get(p, FingerCount)); }

        public TouchFrame Decode(long ms, int x, int y, int pressure, int buttons, int fingers)
        {
            var f = new TouchFrame { Ms = ms, Button = (buttons & 0xFFFF) != 0 };
            if (pressure <= 0) return f;
            f.Pressure = pressure;
            f.Fingers = Math.Max(1, fingers & 0xFF); // the count lags one packet behind the first contact
            f.X = Math.Max(0, Math.Min(1, (x - x0) / w)); f.Y = Math.Max(0, Math.Min(1, 1 - (y - y0) / h));
            return f;
        }
    }
}
