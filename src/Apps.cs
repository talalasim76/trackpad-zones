using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TrackpadZones
{
    public class AppEntry
    {
        public string Name, Target;
        public override string ToString() { return Name; }
    }

    public static class Launcher
    {
        const string AppsFolder = @"shell:AppsFolder\";
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        /// <summary>Opens an app, file, folder or web address. Reports failure through the callback.</summary>
        public static void Open(string target, Action<string> failed)
        {
            // Starting a program can take a while; never hold up the trackpad for it.
            var t = new Thread(() =>
            {
                try
                {
                    var before = AppWindows();
                    ClaimInput(); Thread.Sleep(30); AllowSetForegroundWindow(-1);
                    using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = Folder(target) })) { }
                    BringNewWindowForward(before);
                }
                catch (Win32Exception x) { if (x.NativeErrorCode != 1223) failed(x.Message); } // 1223: the user said no to a Windows prompt
                catch (InvalidOperationException x) { failed(x.Message); }
                catch (FileNotFoundException x) { failed(x.Message); }
            }) { IsBackground = true, Name = "Launch" };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        // Windows only lets a program bring windows forward if it had the latest input. The trackpad tap
        // never reached Windows, so send a key that means nothing (0xE8 is unassigned).
        static void ClaimInput() { keybd_event(0xE8, 0, 0, UIntPtr.Zero); keybd_event(0xE8, 0, 2, UIntPtr.Zero); }

        /// <summary>Ordinary, actually visible program windows (not tool windows, popups or hidden Store app shells).</summary>
        static HashSet<IntPtr> AppWindows()
        {
            var set = new HashSet<IntPtr>();
            EnumWindows((h, l) =>
            {
                int cloaked = 0;
                if (IsWindowVisible(h) && GetWindow(h, 4) == IntPtr.Zero && GetWindowTextLength(h) > 0 && (GetWindowLong(h, -20) & 0x08000080) == 0
                    && (DwmGetWindowAttribute(h, 14, out cloaked, 4) != 0 || cloaked == 0)) set.Add(h);
                return true;
            }, IntPtr.Zero);
            return set;
        }

        /// <summary>
        /// If you were typing or moving the mouse elsewhere at that moment, Windows may open the app behind.
        /// Watch briefly for its window and raise it once. Apps already running come forward by themselves.
        /// </summary>
        static void BringNewWindowForward(HashSet<IntPtr> before)
        {
            for (int i = 0; i < 50; i++)
            {
                Thread.Sleep(100);
                foreach (var h in AppWindows())
                {
                    if (before.Contains(h)) continue;
                    Thread.Sleep(150); // it may be about to come forward by itself
                    for (int n = 0; n < 5 && GetForegroundWindow() != h && IsWindowVisible(h); n++) { ClaimInput(); SetForegroundWindow(h); Thread.Sleep(80); }
                    return;
                }
            }
        }

        static string Folder(string target)
        {
            try { if (Path.IsPathRooted(target) && File.Exists(target)) return Path.GetDirectoryName(target); } catch (ArgumentException) { }
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        /// <summary>Everything in the Start menu, Store apps included. Needs an STA thread; takes about a second.</summary>
        public static List<AppEntry> InstalledApps()
        {
            var list = new List<AppEntry>();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            {
                string name = item.Name, path = item.Path;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path)) continue;
                bool web = path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                list.Add(new AppEntry { Name = name, Target = web ? path : AppsFolder + path });
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        /// <summary>Turns "youtube.com" or a full address into a web target, or returns null if it isn't one.</summary>
        public static AppEntry AsWebAddress(string text)
        {
            text = text.Trim(); if (text.Length < 4 || text.IndexOf(' ') >= 0) return null;
            string full = text.IndexOf("://", StringComparison.Ordinal) > 0 ? text : "https://" + text;
            Uri u;
            if (!Uri.TryCreate(full, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https") || u.Host.IndexOf('.') < 1 || u.Host.EndsWith(".")) return null;
            return new AppEntry { Name = u.Host.StartsWith("www.") ? u.Host.Substring(4) : u.Host, Target = u.AbsoluteUri };
        }
    }

    class AppPicker : Form
    {
        public AppEntry Chosen;
        readonly TextBox search = new TextBox(); readonly ListBox list = new ListBox(); readonly Button ok, browse;
        List<AppEntry> all = new List<AppEntry>(); bool ready;

        public AppPicker()
        {
            Text = "Choose what to open"; Font = new Font("Segoe UI", 9.5f); BackColor = Theme.Back; ForeColor = Theme.Text; Icon = Theme.TrayIcon(true);
            ClientSize = new Size(Theme.S(420), Theme.S(480)); MinimumSize = new Size(Theme.S(340), Theme.S(320)); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = MaximizeBox = false;
            Padding = new Padding(Theme.S(16));
            var tip = new Label { Text = "Search your apps, or type a web address", Dock = DockStyle.Top, Height = Theme.S(24), ForeColor = Theme.Dim };
            search.Dock = DockStyle.Top; search.BackColor = Theme.Pad; search.ForeColor = Theme.Text; search.BorderStyle = BorderStyle.FixedSingle;
            var gap = new Panel { Dock = DockStyle.Top, Height = Theme.S(10) };
            list.Dock = DockStyle.Fill; list.BackColor = Theme.Panel; list.ForeColor = Theme.Text; list.BorderStyle = BorderStyle.None; list.IntegralHeight = false;
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(48), Padding = new Padding(0, Theme.S(12), 0, 0), WrapContents = false };
            ok = SettingsForm.Btn("Use this"); browse = SettingsForm.Btn("Browse for a file…"); bottom.Controls.AddRange(new Control[] { ok, browse });
            Controls.Add(list); Controls.Add(gap); Controls.Add(search); Controls.Add(tip); Controls.Add(bottom);
            AcceptButton = ok; KeyPreview = true;

            search.TextChanged += delegate { Filter(); };
            search.KeyDown += (s, e) =>
            {   // arrow through the results without leaving the search box
                int d = e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Up ? -1 : 0; if (d == 0 || list.Items.Count == 0) return;
                list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + d)); e.Handled = true;
            };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            list.SelectedIndexChanged += delegate { ok.Enabled = list.SelectedItem is AppEntry; };
            list.DoubleClick += delegate { Accept(); }; ok.Click += delegate { Accept(); };
            browse.Click += delegate
            {
                using (var d = new OpenFileDialog { Title = "Choose a program or file", Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*", DereferenceLinks = false })
                    if (d.ShowDialog(this) == DialogResult.OK) { Chosen = new AppEntry { Name = Path.GetFileNameWithoutExtension(d.FileName), Target = d.FileName }; DialogResult = DialogResult.OK; }
            };
            Filter();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e); search.Focus();
            var t = new Thread(() =>
            {
                List<AppEntry> found;
                try { found = Launcher.InstalledApps(); } catch (Exception) { found = new List<AppEntry>(); } // the file browser still works
                try { BeginInvoke((Action)(() => Fill(found))); } catch (InvalidOperationException) { } // closed meanwhile
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        public void Fill(List<AppEntry> apps) { all = apps; ready = true; Filter(); }
        public void SearchFor(string s) { search.Text = s; }

        void Filter()
        {
            string q = search.Text.Trim(); list.BeginUpdate(); list.Items.Clear();
            var web = Launcher.AsWebAddress(q);
            if (web != null) list.Items.Add(new AppEntry { Name = "Open website: " + web.Name, Target = web.Target });
            foreach (var a in all) if (a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)) list.Items.Add(a);
            if (q.Length > 0) foreach (var a in all) if (a.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) > 0) list.Items.Add(a);
            if (list.Items.Count > 0) list.SelectedIndex = 0; else list.Items.Add(ready ? "Nothing found" : "Loading your apps…");
            ok.Enabled = list.SelectedItem is AppEntry; list.EndUpdate();
        }

        void Accept()
        {
            var a = list.SelectedItem as AppEntry; if (a == null) return;
            Chosen = Launcher.AsWebAddress(a.Target) ?? a; DialogResult = DialogResult.OK;
        }
    }
}
