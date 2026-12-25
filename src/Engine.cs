using System;
using System.Collections.Generic;

namespace TrackpadZones
{
    /// <summary>One reading from the trackpad. X/Y are fractions from the top-left corner.</summary>
    public struct TouchFrame
    {
        public long Ms; public int Fingers; public double X, Y; public bool Button;
        /// <summary>How firmly the finger touches, in the driver's units (0 when lifted).</summary>
        public int Pressure;
    }

    /// <summary>
    /// Turns touches into actions. The rules:
    ///  * A gesture belongs to the zone where the finger FIRST lands. Drifting into a zone does nothing.
    ///  * A second finger or a physical click hands the touch straight back to normal trackpad use.
    ///  * Moving in a direction the zone doesn't use also hands it back, so the cursor still works there.
    /// </summary>
    public class Engine
    {
        // Distances are in trackpad heights, so they feel the same in both directions.
        const double SlideStart = 0.035, GiveBack = 0.09, TapDrift = 0.05;
        const int TapMs = 300;
        const double SeekStep = 0.07, TrackStep = 0.30;

        enum State { Idle, Held, Sliding, Ignored }
        State state = State.Idle;
        Zone zone; long t0; double x0, y0, lastPos, value, sentLevel, press; int stepsDone;
        readonly IActions act;

        public double Aspect = 1.5; // width / height
        public Engine(IActions actions) { act = actions; }

        /// <summary>True while a zone owns the finger and the cursor should stay still.</summary>
        public bool Captured { get { return state == State.Held || state == State.Sliding; } }
        public Zone ActiveZone { get { return Captured ? zone : null; } }

        public void Reset() { state = State.Idle; zone = null; }

        public void Frame(TouchFrame f, IList<Zone> zones)
        {
            if (f.Fingers == 0)
            {
                bool tap = state == State.Held && f.Ms - t0 <= TapMs, sought = state == State.Sliding && zone.Slide == SlideAction.Seek;
                Zone z = zone; Reset();
                if (sought) act.Commit(SlideAction.Seek, value); // like a scrubber: jump when let go
                if (!tap) return;
                TapAction t = z.TapAt(x0, y0);
                if (t == TapAction.OpenApp) act.Open(z.AppTarget, z.AppName);
                else if (t != TapAction.None) act.Tap(t);
                return;
            }

            if (state == State.Idle)
            {
                zone = f.Fingers == 1 && !f.Button ? Find(zones, f.X, f.Y) : null;
                state = zone == null ? State.Ignored : State.Held;
                t0 = f.Ms; x0 = f.X; y0 = f.Y; press = f.Pressure;
                return;
            }
            if (state == State.Ignored) return;
            // Rises quickly, fades slowly: firm presses dip mid-slide, and the speed shouldn't flap with them.
            press += (f.Pressure - press) * (f.Pressure > press ? 0.25 : 0.03);
            // Pressing hard can click the pad. Mid-slide on a pressure or seek zone that is part of the gesture, not a click.
            bool click = f.Button && !(state == State.Sliding && (zone.Pressure || zone.Slide == SlideAction.Seek));
            if (f.Fingers > 1 || click) { state = State.Ignored; return; }

            double dx = (f.X - x0) * Aspect, dy = y0 - f.Y; // right and up are positive
            bool vertical = zone.Axis == SlideAxis.Vertical;

            if (state == State.Held)
            {
                double along = Math.Abs(vertical ? dy : dx), across = Math.Abs(vertical ? dx : dy);
                if (zone.Slide == SlideAction.None)
                {
                    if (Math.Max(along, across) > TapDrift) state = State.Ignored;
                    return;
                }
                if (across > GiveBack && across > along) { state = State.Ignored; return; }
                if (along < SlideStart || along < across) return;
                state = State.Sliding; stepsDone = 0;
                lastPos = Position(f, vertical); value = 0;
                if (IsLevel(zone.Slide))
                {
                    value = sentLevel = act.GetLevel(zone.Slide);
                    if (value < 0) state = State.Ignored; // no such control on this machine right now
                }
                return;
            }

            double pos = Position(f, vertical), moved = (pos - lastPos) * zone.Sensitivity;
            if (zone.Pressure) moved *= PressureGain(press);
            lastPos = pos;
            bool seek = zone.Slide == SlideAction.Seek;
            if (seek) moved /= vertical ? zone.H : zone.W; // the length of the zone is the length of the song
            if (IsLevel(zone.Slide))
            {
                value = Math.Max(0, Math.Min(1, value + moved)); // stops at the ends, so reversing responds at once
                double v = seek ? value : Math.Round(value, 2);
                if (Math.Abs(v - sentLevel) >= (seek ? 0.002 : 0.01) - 1e-9) { sentLevel = v; act.SetLevel(zone.Slide, v); }
            }
            else
            {
                value += moved * (vertical ? 1 : Aspect) / (zone.Slide == SlideAction.Tracks ? TrackStep : SeekStep);
                int want = (int)value;
                while (stepsDone < want) { stepsDone++; act.Step(zone.Slide, 1); }
                while (stepsDone > want) { stepsDone--; act.Step(zone.Slide, -1); }
            }
        }

        // Pressure to speed. Tuned on recorded slides: light and normal touches read the same on this pad
        // (about 43-46), only a firm press stands out (51-59), and the pad itself clicks at about 65.
        // So normal slides stay at 1x and a firm press ramps up to 3x.
        public const double FirmStart = 50, FirmFull = 56, FirmGain = 3;
        public static double PressureGain(double p)
        { return 1 + (FirmGain - 1) * Math.Max(0, Math.Min(1, (p - FirmStart) / (FirmFull - FirmStart))); }

        static double Position(TouchFrame f, bool vertical) { return vertical ? 1 - f.Y : f.X; }
        static bool IsLevel(SlideAction a) { return a == SlideAction.Volume || a == SlideAction.Brightness || a == SlideAction.Seek; }

        static Zone Find(IList<Zone> zones, double x, double y)
        {
            for (int i = zones.Count - 1; i >= 0; i--) // later zones are drawn on top
                if (zones[i].HasAction && zones[i].Contains(x, y)) return zones[i];
            return null;
        }
    }
}
