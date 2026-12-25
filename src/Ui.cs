using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrackpadZones
{
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(28, 30, 36), Panel = Color.FromArgb(38, 41, 49), Pad = Color.FromArgb(52, 56, 66),
            Line = Color.FromArgb(84, 90, 104), Text = Color.FromArgb(236, 238, 243), Dim = Color.FromArgb(160, 167, 181), Accent = Color.FromArgb(76, 194, 164);

        public static GraphicsPath Round(RectangleF r, float d)
        {
            var p = new GraphicsPath(); d = Math.Max(1, Math.Min(d, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        public static readonly float Scale = GetScale();
        static float GetScale() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
        public static int S(int n) { return (int)Math.Round(n * Scale); }

        /// <summary>Tray icon: a small trackpad with lit edges when on, and a grey one when off.</summary>
        public static Icon TrayIcon(bool on)
        {
            using (var b = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var p = Round(new RectangleF(2, 5, 28, 22), 8))
                    using (var fill = new SolidBrush(on ? Color.FromArgb(30, 60, 56) : Color.FromArgb(70, 72, 78)))
                    using (var pen = new Pen(on ? Accent : Color.FromArgb(150, 152, 158), 2.5f)) { g.FillPath(fill, p); g.DrawPath(pen, p); }
                    using (var br = new SolidBrush(on ? Accent : Color.FromArgb(150, 152, 158)))
                    { g.FillRectangle(br, 6, 11, 4, 11); g.FillRectangle(br, 22, 11, 4, 11); }
                }
                IntPtr h = b.GetHicon();
                try { using (var tmp = Icon.FromHandle(h)) return (Icon)tmp.Clone(); } finally { DestroyIcon(h); }
            }
        }
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    }

    /// <summary>The small on-screen readout. Never takes focus and lets clicks through.</summary>
    class Overlay : Form
    {
        string label = "", right; double level = -1;
        readonly Timer hide = new Timer { Interval = 900 };

        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Back; Opacity = 0.93; DoubleBuffered = true; Size = new Size(Theme.S(240), Theme.S(64));
            using (var p = Theme.Round(new RectangleF(0, 0, Width, Height), Theme.S(18))) Region = new Region(p);
            hide.Tick += delegate { hide.Stop(); Hide(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        { get { var c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return c; } } // no-activate, tool window, click-through, topmost

        public void Display(string text, double value, string rightText = null)
        {
            label = text; level = value; right = rightText;
            var a = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(a.X + (a.Width - Width) / 2, a.Bottom - Height - Theme.S(48));
            if (!Visible) Show();
            Invalidate(); hide.Stop(); hide.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var f = new Font("Segoe UI Semibold", 11f))
            {
                if (level < 0) { TextRenderer.DrawText(g, label, f, ClientRectangle, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
                var top = new Rectangle(Theme.S(18), Theme.S(9), Width - Theme.S(36), Theme.S(26));
                TextRenderer.DrawText(g, label, f, top, Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, right ?? Math.Round(level * 100) + "%", f, top, Theme.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            var bar = new RectangleF(Theme.S(20), Theme.S(42), Width - Theme.S(40), Theme.S(8));
            using (var p = Theme.Round(bar, bar.Height)) using (var b = new SolidBrush(Theme.Line)) g.FillPath(b, p);
            if (level > 0.005) { bar.Width = Math.Max(bar.Height, bar.Width * (float)level); using (var p = Theme.Round(bar, bar.Height)) using (var b = new SolidBrush(Theme.Accent)) g.FillPath(b, p); }
        }
    }

    /// <summary>Picture of the trackpad. Zones can be dragged and resized; the finger shows up live.</summary>
    class PadView : Control
    {
        public List<Zone> Zones; public Zone Selected; public Zone Active;
        public event Action SelectionChanged, ZonesEdited;
        public double Aspect = 1.5;
        TouchFrame touch;
        Zone drag; int edge; PointF grab; RectangleF start; bool moved;

        public PadView() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); BackColor = Theme.Back; }
        public void ShowTouch(TouchFrame f, Zone active) { touch = f; Active = active; Invalidate(); }

        RectangleF PadRect()
        {
            float m = Theme.S(6), w = Width - 2 * m, h = Height - 2 * m;
            if (w / h > Aspect) w = (float)(h * Aspect); else h = (float)(w / Aspect);
            return new RectangleF((Width - w) / 2, (Height - h) / 2, w, h);
        }
        RectangleF ZoneRect(Zone z)
        { var p = PadRect(); return new RectangleF(p.X + (float)z.X * p.Width, p.Y + (float)z.Y * p.Height, (float)z.W * p.Width, (float)z.H * p.Height); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; var pad = PadRect();
            using (var p = Theme.Round(pad, Theme.S(20))) using (var b = new SolidBrush(Theme.Pad)) using (var pen = new Pen(Theme.Line, 1.5f)) { g.FillPath(b, p); g.DrawPath(pen, p); }
            if (Zones == null) return;
            foreach (var z in Zones)
            {
                var r = ZoneRect(z); r.Inflate(-2, -2); bool sel = z == Selected, act = z == Active;
                using (var p = Theme.Round(r, Theme.S(12)))
                using (var b = new SolidBrush(Color.FromArgb(act ? 190 : sel ? 95 : 48, Theme.Accent)))
                using (var pen = new Pen(sel ? Color.White : Theme.Accent, sel ? 2.2f : 1.3f)) { g.FillPath(b, p); g.DrawPath(pen, p); }
                if (z.HasEnds) DrawEnds(g, z, r);
                DrawLabel(g, z.Name, r);
                if (sel) { float k = Theme.S(9); g.FillRectangle(Brushes.White, r.Right - k, r.Bottom - k, k, k); }
            }
            if (touch.Fingers > 0)
            {
                float x = pad.X + (float)touch.X * pad.Width, y = pad.Y + (float)touch.Y * pad.Height, d = Theme.S(22) * (float)Math.Max(0.6, Math.Min(1.7, touch.Pressure <= 0 ? 1 : touch.Pressure / 48.0)); // grows as you press
                using (var b = new SolidBrush(Color.FromArgb(210, 255, 255, 255))) g.FillEllipse(b, x - d / 2, y - d / 2, d, d);
            }
        }

        static void DrawEnds(Graphics g, Zone z, RectangleF r)
        {
            float e = (float)Zone.EndSize; bool v = z.Axis == SlideAxis.Vertical;
            using (var pen = new Pen(Color.FromArgb(150, Theme.Accent), 1.2f) { DashStyle = DashStyle.Dash })
            using (var f = new Font("Segoe UI", 8.5f)) using (var b = new SolidBrush(Theme.Dim))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                foreach (bool start in new[] { true, false })
                {
                    var a = start ? z.StartTap : z.EndTap; if (a == TapAction.None) continue;
                    bool low = v ? !start : start; // near the left or top
                    var part = v ? new RectangleF(r.X, low ? r.Y : r.Bottom - r.Height * e, r.Width, r.Height * e) : new RectangleF(low ? r.X : r.Right - r.Width * e, r.Y, r.Width * e, r.Height);
                    if (v) g.DrawLine(pen, r.X, low ? part.Bottom : part.Y, r.Right, low ? part.Bottom : part.Y); else g.DrawLine(pen, low ? part.Right : part.X, r.Y, low ? part.Right : part.X, r.Bottom);
                    if (a == TapAction.Back5 || a == TapAction.Forward5) g.DrawString(a == TapAction.Back5 ? "−5 s" : "+5 s", f, b, part, sf);
                }
        }

        static void DrawLabel(Graphics g, string text, RectangleF r)
        {
            using (var f = new Font("Segoe UI Semibold", 9f)) using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                var s = g.Save();
                if (r.Height > r.Width * 1.4f && g.MeasureString(text, f).Width > r.Width - 4)
                { g.TranslateTransform(r.X + r.Width / 2, r.Y + r.Height / 2); g.RotateTransform(-90); r = new RectangleF(-r.Height / 2, -r.Width / 2, r.Height, r.Width); }
                using (var b = new SolidBrush(Theme.Text)) g.DrawString(text, f, b, r, sf);
                g.Restore(s);
            }
        }

        // edge bits: 1 left, 2 top, 4 right, 8 bottom, 0 = move
        int Hit(Zone z, Point p)
        {
            var r = ZoneRect(z); float t = Theme.S(8); int e = 0;
            if (Math.Abs(p.X - r.Left) < t) e |= 1; else if (Math.Abs(p.X - r.Right) < t) e |= 4;
            if (Math.Abs(p.Y - r.Top) < t) e |= 2; else if (Math.Abs(p.Y - r.Bottom) < t) e |= 8;
            return e;
        }
        Zone At(Point p)
        {
            if (Selected != null) { var r = ZoneRect(Selected); r.Inflate(Theme.S(6), Theme.S(6)); if (r.Contains(p)) return Selected; }
            for (int i = Zones.Count - 1; i >= 0; i--) if (ZoneRect(Zones[i]).Contains(p)) return Zones[i];
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); var z = At(e.Location);
            if (z != Selected) { Selected = z; if (SelectionChanged != null) SelectionChanged(); }
            drag = z; moved = false;
            if (z != null) { edge = Hit(z, e.Location); grab = e.Location; start = new RectangleF((float)z.X, (float)z.Y, (float)z.W, (float)z.H); }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drag == null)
            {
                var z = At(e.Location); int h = z == null ? -1 : Hit(z, e.Location);
                Cursor = h < 0 ? Cursors.Default : h == 0 ? Cursors.SizeAll : (h == 1 || h == 4) ? Cursors.SizeWE : (h == 2 || h == 8) ? Cursors.SizeNS : (h == 3 || h == 12) ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return;
            }
            var pad = PadRect(); double dx = (e.X - grab.X) / pad.Width, dy = (e.Y - grab.Y) / pad.Height;
            double l = start.Left, t = start.Top, r = start.Right, b = start.Bottom; const double min = 0.05;
            if (edge == 0)
            {
                drag.X = Math.Max(0, Math.Min(1 - drag.W, l + dx)); drag.Y = Math.Max(0, Math.Min(1 - drag.H, t + dy));
            }
            else
            {
                if ((edge & 1) != 0) l = Math.Max(0, Math.Min(r - min, l + dx));
                if ((edge & 4) != 0) r = Math.Min(1, Math.Max(l + min, r + dx));
                if ((edge & 2) != 0) t = Math.Max(0, Math.Min(b - min, t + dy));
                if ((edge & 8) != 0) b = Math.Min(1, Math.Max(t + min, b + dy));
                drag.X = l; drag.Y = t; drag.W = r - l; drag.H = b - t;
            }
            moved = true; Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        { if (drag != null && moved && ZonesEdited != null) ZonesEdited(); drag = null; }
    }

    class SettingsForm : Form
    {
        readonly Config cfg; readonly Action changed; readonly Action<bool> setEnabled;
        readonly PadView pad = new PadView();
        readonly CheckBox on = Check("Gestures on"), overlay = Check("Show on-screen level"), startup = Check("Start with Windows");
        readonly TextBox name = new TextBox(); readonly ComboBox slide = Combo(), axis = Combo(), tap = Combo(), startTap = Combo(), endTap = Combo(); readonly Label startLabel = new Label(), endLabel = new Label();
        // The ends can do anything a tap can, except opening an app (a zone holds only one app).
        static readonly TapAction[] EndActions = Array.FindAll((TapAction[])Enum.GetValues(typeof(TapAction)), t => t != TapAction.OpenApp);
        readonly TrackBar sens = new TrackBar { Minimum = 1, Maximum = 12, TickFrequency = 1, AutoSize = false };
        readonly Label status = new Label { AutoEllipsis = true }, hint = new Label(), fingerStatus = new Label(); readonly TableLayoutPanel home = new TableLayoutPanel(); readonly ComboBox fingerDoes = Combo(); readonly Button fingerApp = Btn("Choose app…"); readonly TableLayoutPanel edit = new TableLayoutPanel();
        readonly Button del = Btn("Delete zone"), app = Btn("Choose app…"); readonly CheckBox pressure = Check("Press harder to go faster"); bool loading;

        static readonly string[] SlideNames = { "Nothing", "Volume", "Brightness", "Seek in song or video", "Change track", "Arrow keys (active window)" };
        static readonly string[] TapNames = { "Nothing", "Play / pause", "Next track", "Previous track", "Mute", "Volume up", "Volume down", "Brightness up", "Brightness down", "Show desktop", "Task view", "Lock screen", "Open an app…", "Back 5 s", "Forward 5 s", "Mute microphone" };

        static CheckBox Check(string t) { return new CheckBox { Text = t, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 0, Theme.S(18), 0) }; }
        static ComboBox Combo() { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Pad, ForeColor = Theme.Text, Dock = DockStyle.Top }; }
        public static Button Btn(string t)
        { var b = new Button { Text = t, FlatStyle = FlatStyle.Flat, ForeColor = Theme.Text, BackColor = Theme.Pad, AutoSize = true, Padding = new Padding(Theme.S(6), Theme.S(2), Theme.S(6), Theme.S(2)), Margin = new Padding(0, 0, Theme.S(8), 0) }; b.FlatAppearance.BorderColor = Theme.Line; return b; }

        public SettingsForm(Config c, Action onChanged, Action<bool> enable)
        {
            cfg = c; changed = onChanged; setEnabled = enable;
            Text = "Trackpad Zones"; Font = new Font("Segoe UI", 9.5f); BackColor = Theme.Back; ForeColor = Theme.Text; Icon = Theme.TrayIcon(true);
            ClientSize = new Size(Theme.S(860), Theme.S(590)); MinimumSize = new Size(Theme.S(760), Theme.S(625)); StartPosition = FormStartPosition.CenterScreen;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(46), Padding = new Padding(Theme.S(18), Theme.S(14), 0, 0), WrapContents = false };
            top.Controls.AddRange(new Control[] { on, overlay, startup });

            var side = new Panel { Dock = DockStyle.Right, Width = Theme.S(260), BackColor = Theme.Panel, Padding = new Padding(Theme.S(18)) };
            edit.Dock = DockStyle.Fill; edit.ColumnCount = 1;
            name.BackColor = Theme.Pad; name.ForeColor = Theme.Text; name.BorderStyle = BorderStyle.FixedSingle; name.Dock = DockStyle.Top; name.MaxLength = 24;
            sens.Dock = DockStyle.Top; sens.Height = Theme.S(34); sens.BackColor = Theme.Panel;
            slide.Items.AddRange(SlideNames); axis.Items.AddRange(new object[] { "Up / down", "Left / right" }); tap.Items.AddRange(TapNames);
            Row("Name", name); Row("Slide controls", slide); Row("Direction", axis); Row("Slide speed", sens); edit.Controls.Add(pressure); Row("Tap does", tap);
            app.AutoSize = false; app.Dock = DockStyle.Top; app.Height = Theme.S(32); app.AutoEllipsis = true; app.Margin = new Padding(0, Theme.S(8), 0, 0); edit.Controls.Add(app);
            foreach (var c2 in new[] { startTap, endTap })
            { foreach (var t in EndActions) c2.Items.Add(t == TapAction.None ? "Same" : TapNames[(int)t]); c2.DropDownWidth = Theme.S(170); c2.MaxDropDownItems = 16; }
            var ends = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Dock = DockStyle.Top, Height = Theme.S(58), Margin = new Padding(0) };
            ends.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); ends.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            foreach (var l in new[] { startLabel, endLabel }) { l.AutoSize = true; l.ForeColor = Theme.Dim; l.Margin = new Padding(0, Theme.S(9), 0, Theme.S(3)); }
            startTap.Margin = new Padding(0, 0, Theme.S(4), 0); endTap.Margin = new Padding(Theme.S(4), 0, 0, 0); endLabel.Margin = new Padding(Theme.S(4), Theme.S(9), 0, Theme.S(3));
            ends.Controls.Add(startLabel, 0, 0); ends.Controls.Add(endLabel, 1, 0); ends.Controls.Add(startTap, 0, 1); ends.Controls.Add(endTap, 1, 1); edit.Controls.Add(ends);
            del.Margin = new Padding(0, Theme.S(16), 0, 0); edit.Controls.Add(del);
            // Shown while no zone is selected
            home.Dock = DockStyle.Fill; home.ColumnCount = 1;
            hint.ForeColor = Theme.Dim; hint.Dock = DockStyle.Top; hint.Height = Theme.S(100); hint.Margin = new Padding(0, Theme.S(6), 0, Theme.S(18)); hint.Text = "Select a zone on the trackpad to change it. Drag it to move it, or drag its edges to resize it.\n\nClick an empty spot to come back here.";
            fingerDoes.Items.AddRange(TapNames); fingerDoes.Margin = new Padding(0);
            fingerApp.AutoSize = false; fingerApp.Dock = DockStyle.Top; fingerApp.Height = Theme.S(32); fingerApp.AutoEllipsis = true; fingerApp.Margin = new Padding(0, Theme.S(8), 0, 0);
            fingerStatus.ForeColor = Theme.Dim; fingerStatus.Dock = DockStyle.Top; fingerStatus.Height = Theme.S(44); fingerStatus.Margin = new Padding(0, Theme.S(8), 0, 0);
            home.Controls.Add(hint); home.Controls.Add(new Label { Text = "Fingerprint swipe does", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 0, 0, Theme.S(3)) });
            home.Controls.Add(fingerDoes); home.Controls.Add(fingerApp); home.Controls.Add(fingerStatus);
            side.Controls.Add(edit); side.Controls.Add(home);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(52), Padding = new Padding(Theme.S(18), Theme.S(8), 0, 0), WrapContents = false };
            var add = Btn("Add zone"); var reset = Btn("Restore defaults"); status.ForeColor = Theme.Dim; status.AutoSize = true; status.Margin = new Padding(Theme.S(6), Theme.S(8), 0, 0);
            bottom.Controls.AddRange(new Control[] { add, reset, status });

            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(14), Theme.S(4), Theme.S(14), Theme.S(4)) }; pad.Dock = DockStyle.Fill; pad.Zones = cfg.Zones; mid.Controls.Add(pad);
            Controls.Add(mid); Controls.Add(bottom); Controls.Add(top); Controls.Add(side);

            on.Checked = cfg.Enabled; overlay.Checked = cfg.ShowOverlay; startup.Checked = Startup.IsOn;
            on.CheckedChanged += delegate { if (!loading) setEnabled(on.Checked); };
            overlay.CheckedChanged += delegate { cfg.ShowOverlay = overlay.Checked; changed(); };
            startup.CheckedChanged += delegate { Startup.Set(startup.Checked); };
            pad.SelectionChanged += LoadZone; pad.ZonesEdited += delegate { changed(); };
            name.TextChanged += delegate { Apply(z => z.Name = name.Text); };
            slide.SelectedIndexChanged += delegate { Apply(z => z.Slide = (SlideAction)slide.SelectedIndex); sens.Enabled = pressure.Enabled = slide.SelectedIndex > 0; };
            slide.SelectionChangeCommitted += delegate
            {   // a new seek zone starts out with skip buttons on its ends
                if (slide.SelectedIndex != (int)SlideAction.Seek || pad.Selected == null || pad.Selected.HasEnds) return;
                Apply(z => { z.StartTap = TapAction.Back5; z.EndTap = TapAction.Forward5; if (z.W > z.H) z.Axis = SlideAxis.Horizontal; }); LoadZone();
            };
            startTap.SelectedIndexChanged += delegate { Apply(z => z.StartTap = EndActions[startTap.SelectedIndex]); };
            endTap.SelectedIndexChanged += delegate { Apply(z => z.EndTap = EndActions[endTap.SelectedIndex]); };
            axis.SelectedIndexChanged += delegate { Apply(z => z.Axis = (SlideAxis)axis.SelectedIndex); NameEnds(); };
            tap.SelectedIndexChanged += delegate { Apply(z => z.Tap = (TapAction)tap.SelectedIndex); ShowApp(); };
            tap.SelectionChangeCommitted += delegate { if (tap.SelectedIndex == (int)TapAction.OpenApp && pad.Selected != null && pad.Selected.AppTarget.Length == 0) BeginInvoke((Action)ChooseApp); };
            app.Click += delegate { ChooseApp(); };
            pressure.CheckedChanged += delegate { Apply(z => z.Pressure = pressure.Checked); };
            sens.ValueChanged += delegate { Apply(z => z.Sensitivity = sens.Value * 0.25); };
            add.Click += delegate { Edit(l => { var z = new Zone("New zone", 0.38, 0.38, 0.24, 0.24, SlideAction.None, SlideAxis.Vertical, TapAction.PlayPause); l.Add(z); pad.Selected = z; }); };
            del.Click += delegate { Edit(l => { l.Remove(pad.Selected); pad.Selected = null; }); };
            reset.Click += delegate
            {
                if (MessageBox.Show(this, "Replace all your zones with the original five?", "Restore defaults", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                Edit(l => { l.Clear(); l.AddRange(Config.DefaultZones()); pad.Selected = null; });
            };
            fingerDoes.SelectedIndex = (int)cfg.FingerSwipe; ShowFingerApp();
            fingerDoes.SelectedIndexChanged += delegate { cfg.FingerSwipe = (TapAction)fingerDoes.SelectedIndex; ShowFingerApp(); changed(); };
            fingerDoes.SelectionChangeCommitted += delegate { if (cfg.FingerSwipe == TapAction.OpenApp && cfg.FingerAppTarget.Length == 0) BeginInvoke((Action)ChooseFingerApp); };
            fingerApp.Click += delegate { ChooseFingerApp(); };
            LoadZone();
        }

        void ShowFingerApp()
        { fingerApp.Visible = cfg.FingerSwipe == TapAction.OpenApp; fingerApp.Text = cfg.FingerAppTarget.Length == 0 ? "Choose app…" : cfg.FingerAppName; }
        void ChooseFingerApp()
        {
            using (var p = new AppPicker())
            {
                if (p.ShowDialog(this) != DialogResult.OK || p.Chosen == null) return;
                cfg.FingerAppTarget = p.Chosen.Target; cfg.FingerAppName = p.Chosen.Name;
            }
            ShowFingerApp(); changed();
        }
        public void ShowFingerStatus(string s) { fingerStatus.Text = s; }

        void Row(string label, Control c)
        { edit.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, Theme.S(9), 0, Theme.S(3)) }); c.Margin = new Padding(0); edit.Controls.Add(c); }

        // The touch thread reads cfg.Zones, so edits build a new list and swap it in.
        void Edit(Action<List<Zone>> change) { var l = new List<Zone>(cfg.Zones); change(l); cfg.Zones = l; pad.Zones = l; LoadZone(); changed(); pad.Invalidate(); }
        void Apply(Action<Zone> change) { if (loading || pad.Selected == null) return; change(pad.Selected); changed(); pad.Invalidate(); }

        void LoadZone()
        {
            var z = pad.Selected; edit.Visible = z != null; home.Visible = z == null; if (z == null) return;
            loading = true;
            name.Text = z.Name; slide.SelectedIndex = (int)z.Slide; axis.SelectedIndex = (int)z.Axis; tap.SelectedIndex = (int)z.Tap;
            sens.Value = Math.Max(sens.Minimum, Math.Min(sens.Maximum, (int)Math.Round(z.Sensitivity / 0.25))); sens.Enabled = pressure.Enabled = z.Slide != SlideAction.None;
            pressure.Checked = z.Pressure; ShowApp(); NameEnds();
            startTap.SelectedIndex = Math.Max(0, Array.IndexOf(EndActions, z.StartTap)); endTap.SelectedIndex = Math.Max(0, Array.IndexOf(EndActions, z.EndTap));
            loading = false;
        }

        void NameEnds()
        { bool h = axis.SelectedIndex == (int)SlideAxis.Horizontal; startLabel.Text = h ? "Tap left end" : "Tap bottom end"; endLabel.Text = h ? "Tap right end" : "Tap top end"; }

        void ShowApp()
        {
            var z = pad.Selected; app.Visible = z != null && z.Tap == TapAction.OpenApp;
            if (z != null) app.Text = z.AppTarget.Length == 0 ? "Choose app…" : z.AppName;
        }

        void ChooseApp()
        {
            var z = pad.Selected; if (z == null) return;
            using (var p = new AppPicker())
            {
                if (p.ShowDialog(this) != DialogResult.OK || p.Chosen == null) return;
                bool rename = z.Name == "New zone" || (z.AppName.Length > 0 && z.Name == z.AppName);
                z.AppTarget = p.Chosen.Target; z.AppName = p.Chosen.Name;
                if (rename) z.Name = z.AppName.Length > 24 ? z.AppName.Substring(0, 24) : z.AppName;
            }
            LoadZone(); changed(); pad.Invalidate();
        }

        public void ShowTouch(TouchFrame f, Zone active, double aspect) { pad.Aspect = aspect; pad.ShowTouch(f, active); }
        public void ShowEnabled(bool v) { loading = true; on.Checked = v; loading = false; }
        public void ShowStatus(string s) { status.Text = s; }
        public void SelectZone(int i) { pad.Selected = cfg.Zones[i]; LoadZone(); pad.Invalidate(); }
    }

    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "TrackpadZones";
        static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }
        public static bool IsOn
        { get { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return k != null && string.Equals(k.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase); } }
        public static void Set(bool on)
        { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key)) { if (on) k.SetValue(Name, Command); else k.DeleteValue(Name, false); } }
    }
}
