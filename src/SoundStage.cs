using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("StereoApp")]
[assembly: System.Reflection.AssemblyProduct("StereoApp")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.0.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("2.0")]

namespace SoundStage
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool first;
            using (var instance = new System.Threading.Mutex(true, "Local\\StereoApp.Instance", out first))
            using (var show = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, "Local\\StereoApp.Show"))
            {
                if (!first) { show.Set(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var window = new MixerForm(show))
                {
                    bool hidden = Array.IndexOf(args, "--startup") >= 0 || window.StartHidden;
                    if (!hidden) window.Show();
                    Application.Run(window.Context);
                }
            }
        }
    }

    internal static class Palette
    {
        public static readonly Color Background = Color.FromArgb(17,22,34);
        public static readonly Color Card = Color.FromArgb(27,35,51);
        public static readonly Color Text = Color.FromArgb(234,240,252);
        public static readonly Color Muted = Color.FromArgb(157,175,201);
        public static readonly Color Accent = Color.FromArgb(80,220,186);
        public static readonly Color Hover = Color.FromArgb(38,49,67);
        public static readonly Color Border = Color.FromArgb(67,82,104);

        private sealed class DarkButton : Button
        {
            protected override bool ShowFocusCues { get { return false; } }

            public override void NotifyDefault(bool value)
            {
                // Dialogs still route Enter through AcceptButton. Only suppress the
                // native white default border, which persists after deactivation.
                base.NotifyDefault(false);
            }
        }

        public static Button Button(string caption)
        {
            var button = new DarkButton { Text = caption, FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Text,
                Margin = new Padding(0), Cursor = Cursors.Hand, TextAlign = ContentAlignment.MiddleCenter };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.BorderColor = Card;
            button.FlatAppearance.MouseOverBackColor = Hover;
            button.SizeChanged += delegate { Round(button, button.Height, 6); };
            Round(button, button.Height, 6);
            return button;
        }

        public static void Round(Control control, int height, int radius)
        {
            int width = control.ClientSize.Width;
            if (width <= 0 || height <= 0) return;
            int arc = Math.Min(radius * 2, Math.Min(width, height));
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddArc(0, 0, arc, arc, 180, 90);
                path.AddArc(width - arc, 0, arc, arc, 270, 90);
                path.AddArc(width - arc, height - arc, arc, arc, 0, 90);
                path.AddArc(0, height - arc, arc, arc, 90, 90);
                path.CloseFigure();
                control.Region = new Region(path);
            }
        }

        public static void DrawRounded(Graphics graphics, Rectangle bounds, int radius, Color fill, Color stroke)
        {
            float w = bounds.Width - 1, h = bounds.Height - 1;
            float d = Math.Min(radius * 2, Math.Min(w, h));
            if (d <= 0) return;
            float left = bounds.Left + .5f, top = bounds.Top + .5f;
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddArc(left, top, d, d, 180, 90);
                path.AddArc(left + w - d, top, d, d, 270, 90);
                path.AddArc(left + w - d, top + h - d, d, d, 0, 90);
                path.AddArc(left, top + h - d, d, d, 90, 90);
                path.CloseFigure();
                var previous = graphics.SmoothingMode;
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                if (fill.A != 0)
                    using (var brush = new SolidBrush(fill)) graphics.FillPath(brush, path);
                if (stroke.A != 0)
                    using (var pen = new Pen(stroke, .8f)) graphics.DrawPath(pen, path);
                graphics.SmoothingMode = previous;
            }
        }
    }

    internal sealed class OutputMenuRenderer : ToolStripProfessionalRenderer
    {
        public static readonly OutputMenuRenderer Instance = new OutputMenuRenderer();

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var brush = new SolidBrush(Palette.Card))
                e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(Palette.Hover))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            using (var brush = new SolidBrush(Palette.Hover))
                e.Graphics.FillRectangle(brush, 0, 0, e.Item.Width, e.Item.Height);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var option = e.Item as ToolStripMenuItem;
            e.TextColor = !e.Item.Enabled ? Palette.Muted :
                option != null && option.Checked ? Palette.Accent : Palette.Text;
            base.OnRenderItemText(e);
        }
    }

    internal sealed class MixerForm : Form
    {
        private sealed class MixerRows : Panel
        {
            public MixerRows() { DoubleBuffered = true; }
        }

        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = 49 };
        private readonly Panel rows = new MixerRows { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(5) };
        private readonly Label title = new Label { Text = "StereoApp", ForeColor = Palette.Text };
        private readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 24, ForeColor = Palette.Muted, AutoEllipsis = true };
        private readonly Button settings = Palette.Button("Settings");
        private readonly Button devices = Palette.Button("Master I/O");
        private readonly Button mixer = Palette.Button("Mixer");
        private readonly Label subtitle = new Label { Text = "Volume and stereo balance for each app.", ForeColor = Palette.Muted };
        private readonly Font largeTitle = new Font("Segoe UI", 24, FontStyle.Bold);
        private readonly Font toolbarFont = new Font("Segoe UI", 10);
        private Size savedSize;
        private readonly Timer meter = new Timer { Interval = 100 };
        private readonly Timer scan = new Timer { Interval = 1400 };
        private readonly Timer masterWatch = new Timer { Interval = 400 };
        private readonly Timer zoomFrame = new Timer { Interval = 95 };
        private readonly Timer zoomSave = new Timer { Interval = 350 };
        private readonly Dictionary<string, SessionCard> cards = new Dictionary<string, SessionCard>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Session> live = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Session> pannedSessions = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, string> routeSnapshots = new Dictionary<int, string>();
        private readonly Dictionary<string, float> pans = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly NotifyIcon tray;
        private readonly System.Threading.EventWaitHandle showEvent;
        private readonly ZoomFilter zoomFilter;
        private bool exiting, dirty;
        private string masterDefaults;
        private int closeMode;
        private int zoom = 100;
        private int displayedZoom;
        private Font uiFont;
        private readonly string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StereoApp");
        private readonly MixerMapping hardwareMapping;
        private readonly MixerSerial hardware;
        private readonly HardwareVolume hardwareVolume;
        private bool scanningSessions, readingMaster, readingLevels, closing;
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public ApplicationContext Context { get; private set; }
        public bool StartHidden { get; private set; }

        public MixerForm(System.Threading.EventWaitHandle showEvent)
        {
            this.showEvent = showEvent;
            hardwareMapping = LoadHardwareMapping();
            closeMode = hardwareMapping.CloseMode;
            StartHidden = hardwareMapping.StartHidden;
            zoom = hardwareMapping.Zoom;
            savedSize = hardwareMapping.MainWindowSize;
            foreach (var item in hardwareMapping.Pans) pans[item.Key] = item.Value;
            hardware = new MixerSerial(hardwareMapping.Port);
            hardwareVolume = new HardwareVolume(hardware, hardwareMapping);
            Context = new ApplicationContext(this);
            Text = "StereoApp V2.0";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Palette.Background;
            ForeColor = Palette.Text;
            MinimumSize = new Size(250, 130);
            Size area = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            Size = savedSize.IsEmpty ? new Size(740, 430) :
                new Size(Math.Min(area.Width, savedSize.Width), Math.Min(area.Height, savedSize.Height));
            StartPosition = FormStartPosition.CenterScreen;
            Controls.Add(rows);
            Controls.Add(status);
            Controls.Add(header);
            header.Controls.AddRange(new Control[] { title, subtitle, devices, mixer, settings });
            ClientSizeChanged += delegate { PlaceHeader(); };
            rows.Resize += delegate { FitRows(); };
            settings.Click += delegate { ShowSettings(); };
            devices.Click += delegate { ShowMasterIO(); };
            mixer.Click += delegate { ShowHardwareMixer(); };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open StereoApp", null, delegate { Reveal(); });
            menu.Items.Add("Settings", null, delegate { Reveal(); ShowSettings(); });
            menu.Items.Add("Exit", null, delegate { exiting = true; Close(); });
            tray = new NotifyIcon { Icon = Icon, Text = "StereoApp", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { Reveal(); };
            meter.Tick += delegate { UpdateLevels(); };
            scan.Tick += delegate
            {
                if (Visible && WindowState != FormWindowState.Minimized)
                {
                    RefreshList();
                }
                if (dirty) SavePans();
            };
            masterWatch.Tick += delegate { SyncMasterDevices(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (dirty) SavePans();
                SavePreferences();
                if (!exiting && e.CloseReason == CloseReason.UserClosing && closeMode != 0)
                {
                    e.Cancel = true;
                    if (closeMode == 1) WindowState = FormWindowState.Minimized;
                    else Hide();
                    return;
                }
                closing = true;
                hardwareVolume.Dispose();
                hardware.Dispose();
                ResetBalanceOnExit();
            };
            zoomFrame.Tick += delegate { zoomFrame.Stop(); ApplyZoom(); };
            zoomSave.Tick += delegate { zoomSave.Stop(); SavePreferences(); };
            FormClosed += delegate { meter.Dispose(); scan.Dispose(); masterWatch.Dispose(); zoomFrame.Dispose(); zoomSave.Dispose(); tray.Dispose(); menu.Dispose(); };
            ResizeEnd += delegate { SavePreferences(); };
            FormClosed += delegate { largeTitle.Dispose(); toolbarFont.Dispose(); };
            zoomFilter = new ZoomFilter(this);
            Application.AddMessageFilter(zoomFilter);
            FormClosed += delegate { Application.RemoveMessageFilter(zoomFilter); if (uiFont != null) uiFont.Dispose(); };
            PlaceHeader();
            ApplyZoom();
            Shown += delegate { SyncMasterDevices(true); };
            meter.Start();
            scan.Start();
            masterWatch.Start();
        }

        private void Reveal()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            SyncMasterDevices(true);
        }

        private async void SyncMasterDevices(bool forceRefresh = false)
        {
            if (readingMaster || closing) return;
            readingMaster = true;
            try
            {
                string currentDefaults = await Task.Run(() => Audio.GetMasterDefaults());
                if (closing || IsDisposed) return;
                bool changed = masterDefaults != null && masterDefaults != currentDefaults &&
                    !hardwareVolume.IsOwnMasterChange(masterDefaults, currentDefaults);
                masterDefaults = currentDefaults;
                if (changed) ResetToWindows();
                else if (forceRefresh) RefreshList();
            }
            catch (Exception ex) { Audio.Log("Read default devices", ex); }
            finally { readingMaster = false; }
        }

        private sealed class MixerSnapshot
        {
            public List<AudioDevice> Devices;
            public List<Session> Sessions;
            public readonly Dictionary<int, string> Routes = new Dictionary<int, string>();
            public readonly Dictionary<int, string> Preferences = new Dictionary<int, string>();

            public static MixerSnapshot Capture()
            {
                var snapshot = new MixerSnapshot();
                snapshot.Devices = Audio.GetDevices();
                var found = Audio.GetSessions(snapshot.Devices);
                foreach (var session in found)
                {
                    int pid = session.ProcessId;
                    if (session.IsSystem || pid <= 0 || snapshot.Routes.ContainsKey(pid)) continue;
                    try
                    {
                        string output;
                        snapshot.Routes[pid] = AppRouting.Signature(pid, out output);
                        snapshot.Preferences[pid] = output;
                    }
                    catch (COMException) { }
                }
                snapshot.Sessions = Audio.SelectMixerSessions(found);
                return snapshot;
            }
        }

        private bool ReadRoutingChanges(Dictionary<int, string> routes)
        {
            bool changed = false;
            foreach (var pair in routes)
            {
                string previous;
                changed |= routeSnapshots.TryGetValue(pair.Key, out previous) && previous != pair.Value;
                routeSnapshots[pair.Key] = pair.Value;
            }
            foreach (int pid in new List<int>(routeSnapshots.Keys))
                if (!routes.ContainsKey(pid)) routeSnapshots.Remove(pid);
            return changed;
        }

        private void ResetToWindows()
        {
            ClearStereoOverrides();
            RefreshList();
        }

        private void ClearStereoOverrides()
        {
            pans.Clear();
            SavePans();
            ResetBalanceOnExit();
        }

        private void SetBalance(Session session, float balance)
        {
            session.SetPan(balance);
            if (balance == 0) pannedSessions.Remove(session.Key);
            else pannedSessions[session.Key] = session;
        }

        private void ResetBalanceOnExit()
        {
            var sessions = new Dictionary<string, Session>(pannedSessions, StringComparer.OrdinalIgnoreCase);
            foreach (var session in live.Values)
                if (session.CanPan && session.Pan != 0) sessions[session.Key] = session;
            try
            {
                foreach (var session in Audio.GetSessions())
                    if (session.CanPan && session.Pan != 0) sessions[session.Key] = session;
            }
            catch (Exception ex) { Audio.Log("Find sessions to center on exit", ex); }
            foreach (var session in sessions.Values)
            {
                try { session.SetPan(0); }
                catch (Exception ex) { Audio.Log("Center stereo balance on exit", ex); }
            }
            pannedSessions.Clear();
        }

        private void PlaceHeader()
        {
            int width = ClientSize.Width;
            bool wide = width > 640;
            devices.Font = mixer.Font = settings.Font = subtitle.Font = toolbarFont;
            int line = wide ? 41 : 32;
            int masterWidth = wide ? 120 : 84;
            int mixerWidth = wide ? 96 : 55;
            int settingsWidth = wide ? 96 : 69;
            int gap = wide ? 8 : 5;
            subtitle.Visible = wide;
            title.Visible = wide;
            title.Font = largeTitle;
            int x = wide ? 28 : 8;
            int y = wide ? 124 : 6;
            header.Height = y + line + (wide ? 8 : y);
            title.SetBounds(x, 26, Math.Max(1, width - 56), 45);
            subtitle.SetBounds(x, 79, Math.Max(1, width - 56), line);
            devices.SetBounds(wide ? x : width - masterWidth - mixerWidth - settingsWidth - gap * 2 - 7, y, masterWidth, line);
            mixer.SetBounds(devices.Right + gap, y, mixerWidth, line);
            settings.SetBounds(mixer.Right + gap, y, settingsWidth, line);
            rows.Padding = new Padding(wide ? 28 : 5, wide ? 5 : 0, wide ? 28 : 5, 5);
        }

        private void FitRows()
        {
            int w = Math.Max(1, rows.ClientSize.Width - rows.Padding.Horizontal);
            foreach (var card in cards.Values) card.Width = w;
        }

        private void ApplyZoom()
        {
            if (displayedZoom == zoom) return;
            displayedZoom = zoom;
            var old = uiFont;
            uiFont = new Font("Segoe UI", 10f * zoom / 100f);
            bool freeze = rows.IsHandleCreated && rows.Visible;
            if (freeze) SendMessage(rows.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); // WM_SETREDRAW
            rows.SuspendLayout();
            try
            {
                rows.Font = uiFont;
                foreach (var card in cards.Values) card.ScaleRow();
            }
            finally
            {
                rows.ResumeLayout();
                if (freeze)
                {
                    SendMessage(rows.Handle, 0x000B, new IntPtr(1), IntPtr.Zero);
                    RedrawWindow(rows.Handle, IntPtr.Zero, IntPtr.Zero, 0x01A1); // invalidate and repaint children without background erase
                }
                if (old != null) old.Dispose();
            }
            FitRows();
        }

        private void QueueZoom(int steps)
        {
            int next = Math.Max(60, Math.Min(275, zoom + steps * 10));
            if (zoom == next) return;
            zoom = next;
            zoomFrame.Stop();
            zoomFrame.Start();
            zoomSave.Stop();
            zoomSave.Start();
        }

        private sealed class ZoomFilter : IMessageFilter
        {
            private readonly MixerForm owner;
            private int wheelRemainder;
            public ZoomFilter(MixerForm owner) { this.owner = owner; }
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != 0x20A || (Control.ModifierKeys & Keys.Control) == 0) return false;
                Control target = Control.FromChildHandle(m.HWnd);
                if (target == null || target.FindForm() != owner) return false;
                int delta = (short)(m.WParam.ToInt64() >> 16);
                if (delta == 0) return true;
                wheelRemainder += delta;
                int steps = wheelRemainder / 120;
                wheelRemainder %= 120;
                if (steps != 0) owner.QueueZoom(steps);
                return true;
            }
        }

        private async void RefreshList()
        {
            if (scanningSessions || closing) return;
            scanningSessions = true;
            try
            {
                var snapshot = await Task.Run(() => MixerSnapshot.Capture());
                if (closing || IsDisposed) return;
                var outputs = snapshot.Devices;
                var preferences = snapshot.Preferences;
                bool routingChanged = ReadRoutingChanges(snapshot.Routes);
                var selected = snapshot.Sessions;
                bool external = selected.Exists(session =>
                {
                    Session previous;
                    return live.TryGetValue(session.AppKey, out previous) && previous.Key == session.Key &&
                        ((Math.Abs(previous.Volume - session.Volume) > .0001f && !hardwareVolume.IsOwnVolume(session.Key, session.Volume))
                         || previous.Muted != session.Muted);
                });
                if (external || routingChanged)
                {
                    ClearStereoOverrides();
                    foreach (var session in selected) session.Pan = 0;
                }
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                rows.SuspendLayout();
                try
                {
                    foreach (var s in selected)
                    {
                        string key = s.AppKey;
                        keep.Add(key);
                        Session previous;
                        if ((!live.TryGetValue(key, out previous) || previous.Key != s.Key) && !s.IsSystem && s.CanPan)
                        {
                            float saved;
                            if (pans.TryGetValue(s.BalanceKey, out saved) || pans.TryGetValue(s.ProcessName, out saved))
                                SetBalance(s, saved);
                        }
                        SessionCard card;
                        if (!cards.TryGetValue(key, out card))
                        {
                            card = new SessionCard(s, s.Pan,
                                (k, p) => Apply(key, "Stereo balance", current =>
                                {
                                    SetBalance(current, p);
                                    if (!current.IsSystem) { pans[current.BalanceKey] = p; dirty = true; }
                                }),
                                (k, v) => Apply(key, "Volume", current => current.SetVolume(v)),
                                null);
                            card.RouteChanged = pid =>
                            {
                                if (pid == 0) SyncMasterDevices(true);
                                else
                                {
                                    routeSnapshots.Remove(pid);
                                    RefreshList();
                                }
                            };
                            card.Dock = DockStyle.Top;
                            cards.Add(key, card);
                            rows.Controls.Add(card);
                            card.ScaleRow();
                            card.BringToFront();
                        }
                        live[key] = s;
                        string preferred;
                        AudioDevice route = null;
                        if (!s.IsSystem && preferences.TryGetValue(s.ProcessId, out preferred))
                            route = Audio.ResolveOutput(outputs, preferred);
                        card.Sync(s, route == null ? s.DeviceName : route.Name, outputs,
                            !s.IsSystem && preferences.ContainsKey(s.ProcessId) ? preferences[s.ProcessId] : null);
                    }
                    foreach (var key in new List<string>(cards.Keys))
                        if (!keep.Contains(key)) { cards[key].Dispose(); cards.Remove(key); live.Remove(key); }
                }
                finally { rows.ResumeLayout(); }
                FitRows();
                if (status.Tag == null) status.Text = selected.Count == 0 ? "Start audio in an app to see its controls." : "";
            }
            catch (Exception ex) { if (!closing) ShowError("Read audio sessions", ex); }
            finally { scanningSessions = false; }
        }

        private sealed class LevelSample
        {
            public string Key;
            public Session Session;
            public float Previous, Volume;
            public bool WasMuted, Muted, Valid;
        }

        private async void UpdateLevels()
        {
            if (closing) return;
            if (showEvent.WaitOne(0)) Reveal();
            InitializeHardwareMapping();
            if (!Visible || WindowState == FormWindowState.Minimized || readingLevels || live.Count == 0) return;
            var samples = new List<LevelSample>();
            foreach (var item in live)
                samples.Add(new LevelSample { Key = item.Key, Session = item.Value,
                    Previous = item.Value.Volume, WasMuted = item.Value.Muted });
            readingLevels = true;
            try
            {
                await Task.Run(delegate
                {
                    foreach (var sample in samples)
                    {
                        try
                        {
                            sample.Session.ReadLevels(out sample.Volume, out sample.Muted);
                            sample.Valid = true;
                        }
                        catch (COMException) { }
                        catch (InvalidComObjectException) { }
                    }
                });
                if (closing || IsDisposed) return;
                bool external = false;
                foreach (var sample in samples)
                {
                    Session current;
                    if (!sample.Valid || !live.TryGetValue(sample.Key, out current) || current != sample.Session ||
                        current.Volume != sample.Previous || current.Muted != sample.WasMuted) continue;
                    current.Volume = sample.Volume;
                    current.Muted = sample.Muted;
                    external |= (Math.Abs(sample.Previous - sample.Volume) > .0001f &&
                        !hardwareVolume.IsOwnVolume(current.Key, sample.Volume)) || sample.WasMuted != sample.Muted;
                    cards[sample.Key].SyncVolume(sample.Volume);
                }
                if (external) ResetToWindows();
            }
            catch (Exception ex) { if (!closing) Audio.Log("Read mixer volume", ex); }
            finally { readingLevels = false; }
        }

        private string HardwarePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config", "config.xml"); } }

        private MixerMapping LoadHardwareMapping()
        {
            try
            {
                if (File.Exists(HardwarePath)) return MixerMapping.Load(HardwarePath);
                string marker = Path.Combine(config, "portable-migrated");
                var options = new MixerMapping();
                if (!File.Exists(marker))
                {
                    options = MixerMapping.Load(Path.Combine(config, "mixer.xml"));
                    LoadLegacyPreferences(options);
                    options.Save(HardwarePath);
                    Directory.CreateDirectory(config);
                    File.WriteAllText(marker, "");
                }
                else options.Save(HardwarePath);
                return options;
            }
            catch (Exception ex) { Audio.Log("Load configuration", ex); return new MixerMapping(); }
        }

        private void SaveHardwareMapping()
        {
            try { hardwareMapping.Save(HardwarePath); }
            catch (Exception ex) { ShowError("Save Mixer mapping", ex); }
        }

        private void ShowHardwareMixer()
        {
            using (var dialog = new MixerDialog(hardwareMapping, hardware,
                delegate { hardwareVolume.Configure(hardwareMapping); SaveHardwareMapping(); }, SaveHardwareMapping, Icon))
                dialog.ShowDialog(this);
        }

        private void InitializeHardwareMapping()
        {
            var frame = hardware.Current;
            if (frame == null || hardwareMapping.Initialized) return;
            hardwareMapping.Initialized = true;
            for (int i = 0; i < frame.Values.Length; i++) hardwareMapping.Sliders.Add(new List<string>());
            hardwareVolume.Configure(hardwareMapping);
            SaveHardwareMapping();
        }

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);

        private void Apply(string key, string action, Action<Session> change)
        {
            try { change(live[key]); status.Tag = null; status.Text = ""; }
            catch (Exception ex) { ShowError(action, ex); }
        }
        private void ShowError(string action, Exception ex)
        {
            status.Tag = true;
            status.Text = action + ": " + ex.Message;
            Audio.Log(action, ex);
        }

        private void LoadLegacyPreferences(MixerMapping target)
        {
            try
            {
                string options = Path.Combine(config, "settings.txt");
                if (File.Exists(options))
                {
                    var values = File.ReadAllLines(options);
                    if (values.Length >= 3)
                    {
                        int number;
                        if (Int32.TryParse(values[0], out number)) target.CloseMode = Math.Max(0, Math.Min(2, number));
                        target.StartHidden = values[1] == "1";
                        int width, height;
                        if (values.Length >= 5 && Int32.TryParse(values[3], out width) && Int32.TryParse(values[4], out height))
                            target.MainWindowSize = new Size(Math.Max(250, width), Math.Max(130, height));
                        if (Int32.TryParse(values[2], out number)) target.Zoom = Math.Max(60, Math.Min(275, number));
                    }
                }
                string path = Path.Combine(config, "pan.txt");
                if (!File.Exists(path)) path = Path.Combine(Path.GetDirectoryName(config), "SoundStage", "pan.txt");
                if (File.Exists(path))
                    foreach (string line in File.ReadAllLines(path))
                    {
                        int split = line.LastIndexOf('|');
                        float value;
                        if (split > 0 && Single.TryParse(line.Substring(split + 1), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out value) && !Single.IsNaN(value))
                            target.Pans[line.Substring(0, split)] = Math.Max(-1, Math.Min(1, value));
                    }
            }
            catch (Exception ex) { Audio.Log("Read preferences", ex); }
        }

        private void SavePreferences()
        {
            hardwareMapping.MainWindowSize = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
            hardwareMapping.CloseMode = closeMode;
            hardwareMapping.StartHidden = StartHidden;
            hardwareMapping.Zoom = zoom;
            SaveHardwareMapping();
        }

        private void SavePans()
        {
            hardwareMapping.Pans.Clear();
            foreach (var pair in pans) hardwareMapping.Pans[pair.Key] = pair.Value;
            dirty = false;
            SaveHardwareMapping();
        }

        private void ShowSettings()
        {
            using (var dialog = new Form { Text = "App settings", BackColor = Palette.Background, ForeColor = Palette.Text, Font = new Font("Segoe UI", 10), ClientSize = new Size(505, 376), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, Icon = Icon })
            {
                var heading = new Label { Text = "App settings", Font = new Font("Segoe UI Semibold", 22), Location = new Point(24, 22), AutoSize = true };
                var label = new Label { Text = "WHEN I CLOSE THE WINDOW", ForeColor = Palette.Muted, Location = new Point(26, 68), AutoSize = true };
                var options = new RadioButton[3];
                string[] captions = { "Close StereoApp", "Minimize to the taskbar", "Hide to the system tray" };
                for (int i = 0; i < options.Length; i++)
                {
                    options[i] = new RadioButton { Text = captions[i], AutoSize = true, Location = new Point(24, 98 + i * 29), Checked = closeMode == i };
                    dialog.Controls.Add(options[i]);
                }
                bool starts;
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                    starts = key != null && key.GetValue("StereoApp") != null;
                var hidden = new CheckBox { Text = "Start hidden in the background", AutoSize = true, Location = new Point(24, 202), Checked = StartHidden };
                var startup = new CheckBox { Text = "Run when Windows starts (always hidden)", AutoSize = true, Location = new Point(24, 233), Checked = starts };
                var detail = new Label { Text = "Reopen from the tray or run StereoApp.exe again.", ForeColor = Palette.Muted, AutoSize = true, Location = new Point(26, 271) };
                var save = Palette.Button("Save settings");
                save.BackColor = Palette.Accent;
                save.ForeColor = Palette.Background;
                save.SetBounds(24, 310, 120, 38);
                save.Click += delegate
                {
                    try
                    {
                        if (startup.Checked)
                        {
                            string command = "\"" + Application.ExecutablePath + "\" --startup";
                            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                            {
                                if (!String.Equals(key.GetValue("StereoApp") as string, command, StringComparison.Ordinal))
                                    key.SetValue("StereoApp", command, Microsoft.Win32.RegistryValueKind.String);
                            }
                        }
                        else
                        {
                            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true))
                                if (key != null) key.DeleteValue("StereoApp", false);
                        }
                        for (int i = 0; i < options.Length; i++) if (options[i].Checked) closeMode = i;
                        StartHidden = hidden.Checked;
                        SavePreferences();
                        dialog.Close();
                    }
                    catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "Save settings"); }
                };
                var cancel = Palette.Button("Cancel");
                cancel.SetBounds(154, 310, 86, 38);
                cancel.DialogResult = DialogResult.Cancel;
                var help = Palette.Button("Help");
                help.SetBounds(250, 310, 86, 38);
                help.Click += delegate { MessageBox.Show(dialog, "Click L or R to lock balance to one ear. Click again or use the center button to reset. Moving the crossfader clears the lock.\r\n\r\nCtrl + mouse wheel changes text size. Use each app’s output menu to choose a playback device. Apps that pin a device internally may need to reopen playback.", "StereoApp Help"); };
                dialog.CancelButton = cancel;
                dialog.Controls.AddRange(new Control[] { heading, label, hidden, startup, detail, save, cancel, help });
                dialog.ShowDialog(this);
            }
        }

        private void ShowMasterIO()
        {
            using (var dialogFont = new Font("Segoe UI", 10))
            using (var refresh = new Timer { Interval = 500 })
            using (var dialog = new Form { Text = "Master I/O", ClientSize = new Size(570, 160),
                StartPosition = FormStartPosition.CenterParent, BackColor = Palette.Background,
                ForeColor = Palette.Text, Font = dialogFont, Icon = Icon, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
            {
                var pending = new string[2];
                var current = new string[2];
                var signatures = new string[2];
                var lists = new FlowLayoutPanel[2];
                var choices = new Dictionary<string, Button>[2];
                var footer = new Panel { Dock = DockStyle.Bottom, Height = 62 };
                var save = Palette.Button("Save");
                save.SetBounds(352, 9, 94, 38);
                save.BackColor = Palette.Accent;
                save.ForeColor = Palette.Background;
                var cancel = Palette.Button("Cancel");
                cancel.SetBounds(454, 9, 94, 38);
                cancel.DialogResult = DialogResult.Cancel;
                footer.Controls.AddRange(new Control[] { save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(22, 16, 22, 0) };
                columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                for (int i = 0; i < lists.Length; i++)
                {
                    lists[i] = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
                    choices[i] = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
                    columns.Controls.Add(lists[i], i, 0);
                }
                dialog.Controls.Add(columns);
                dialog.Controls.Add(footer);

                Action highlight = delegate
                {
                    for (int i = 0; i < lists.Length; i++)
                    {
                        foreach (var choice in choices[i])
                        {
                            bool selected = String.Equals(choice.Key, pending[i] ?? current[i], StringComparison.OrdinalIgnoreCase);
                            choice.Value.BackColor = selected ? Palette.Accent : Palette.Card;
                            choice.Value.ForeColor = selected ? Palette.Background : Palette.Text;
                        }
                    }
                };

                Action populate = delegate
                {
                    var inputs = Audio.GetDevices(EDataFlow.Capture);
                    var outputs = Audio.GetDevices(EDataFlow.Render);
                    var available = new[] { inputs, outputs };
                    int count = Math.Max(1, Math.Max(inputs.Count, outputs.Count));
                    int maxHeight = Screen.FromControl(this).WorkingArea.Height - 50;
                    int buttonHeight = Math.Max(23, Math.Min(42, (maxHeight - 137) / count - 5));
                    int height = 137 + (buttonHeight + 5) * count;
                    if (dialog.ClientSize.Height != height) dialog.ClientSize = new Size(570, height);
                    for (int i = 0; i < lists.Length; i++)
                    {
                        int column = i;
                        var devicesForFlow = available[i];
                        var selected = devicesForFlow.Find(device => device.IsDefault);
                        current[i] = selected == null ? null : selected.Id;
                        if (pending[i] != null && String.Equals(pending[i], current[i], StringComparison.OrdinalIgnoreCase))
                            pending[i] = null;
                        if (pending[i] != null && !devicesForFlow.Exists(device => device.Id == pending[i]))
                            pending[i] = null;
                        string signature = buttonHeight + "|" + String.Join("|", devicesForFlow.ConvertAll(device => device.Id + device.Name).ToArray());
                        if (signatures[i] == signature) continue;
                        signatures[i] = signature;
                        var list = lists[i];
                        list.SuspendLayout();
                        try
                        {
                            while (list.Controls.Count > 0) list.Controls[0].Dispose();
                            choices[i].Clear();
                            list.Controls.Add(new Label { Text = i == 0 ? "Input" : "Output",
                                AutoSize = true, Font = largeTitle, Margin = new Padding(3, 3, 3, 10) });
                            if (devicesForFlow.Count == 0) list.Controls.Add(new Label { Text = "No active devices", AutoSize = true });
                            foreach (var device in devicesForFlow)
                            {
                                var button = Palette.Button(device.Name);
                                button.AutoEllipsis = true;
                                button.Size = new Size(246, buttonHeight);
                                button.Margin = new Padding(3, 0, 3, 5);
                                button.Click += delegate
                                {
                                    pending[column] = String.Equals(device.Id, current[column], StringComparison.OrdinalIgnoreCase) ? null : device.Id;
                                    highlight();
                                };
                                choices[i].Add(device.Id, button);
                                list.Controls.Add(button);
                            }
                        }
                        finally { list.ResumeLayout(); }
                    }
                    highlight();
                };
                save.Click += delegate
                {
                    try
                    {
                        populate();
                        for (int i = 0; i < pending.Length; i++)
                        {
                            string target = pending[i] ?? current[i];
                            if (target == null) continue;
                            Audio.SetDefault(target);
                            pending[i] = null;
                        }
                        dialog.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "Change default device"); }
                };
                refresh.Tick += delegate
                {
                    try { populate(); }
                    catch (Exception ex) { Audio.Log("Refresh Master I/O", ex); }
                };
                try { populate(); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Read audio devices"); return; }
                refresh.Start();
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    masterDefaults = Audio.GetMasterDefaults();
                    ResetToWindows();
                }
            }
        }

    }

    internal sealed class SessionCard : Panel
    {
        private readonly TrackBar volume = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, AccessibleName = "Volume" };
        private readonly TrackBar pan = new TrackBar { Minimum = -100, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, SmallChange = 6, AccessibleName = "Stereo balance" };
        private readonly Label percent = new Label { TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.Transparent };
        private readonly Label name = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
        private readonly PictureBox icon = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
        private readonly Speaker speaker = new Speaker();
        private readonly Button left = Palette.Button("L");
        private readonly Button right = Palette.Button("R");
        private readonly Button center = Palette.Button("");
        private readonly Button output = Palette.Button("");
        private int locked;
        private bool stereo;
        private Session current;
        private int nameWidth, nameGap, percentWidth, buttonWidth;
        private int rowHeight = 97;
        private int controlLine = 26;
        private Rectangle appBadge, volumeBadge;
        private List<AudioDevice> availableOutputs = new List<AudioDevice>();
        private string outputPreference;
        public Action<int> RouteChanged;
        public SessionCard(Session s, float initialPan, Action<string, float> onPan, Action<string, float> onVolume, Action<string, bool> unused)
        {
            current = s;
            BackColor = Palette.Card;
            ForeColor = Palette.Text;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            name.Text = s.DisplayName;
            try
            {
                if (s.IsSystem) icon.Image = MakeSystemIcon();
                else icon.Image = WindowsAppIdentity.CopyAppIcon(s);
            }
            catch { }
            UpdateOutput(s.DeviceName);
            var menu = new ContextMenuStrip
            {
                BackColor = Palette.Card,
                ForeColor = Palette.Text,
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Renderer = OutputMenuRenderer.Instance
            };
            output.TabStop = s.IsSystem || s.ProcessId > 0;
            output.TextAlign = ContentAlignment.MiddleRight;
            output.UseMnemonic = false;
            output.FlatAppearance.MouseOverBackColor = output.TabStop ? Palette.Hover : Palette.Card;
            if (!output.TabStop) output.Cursor = Cursors.Default;
            output.AutoEllipsis = true;
            output.Paint += delegate(object sender, PaintEventArgs e)
            {
                Palette.DrawRounded(e.Graphics, output.ClientRectangle, 6, Color.Transparent, Palette.Border);
            };
            Action fillOutputMenu = delegate
            {
                menu.Font = output.Font;
                while (menu.Items.Count > 0) menu.Items[0].Dispose();
                var target = current;
                if (!target.IsSystem) AddRoute(menu, target, "Windows default", null, String.IsNullOrEmpty(outputPreference));
                foreach (var device in availableOutputs)
                    AddRoute(menu, target, device.Name, device.Id, target.IsSystem ? device.IsDefault :
                        String.Equals(AppRouting.EndpointPath(device.Id), outputPreference, StringComparison.OrdinalIgnoreCase));
                if (menu.Items.Count == 0) menu.Items.Add("No output devices").Enabled = false;
            };
            if (output.TabStop) output.Click += delegate
            {
                output.BeginInvoke((MethodInvoker)delegate
                {
                    if (output.IsDisposed || !output.Visible || menu.Visible) return;
                    fillOutputMenu();
                    menu.Show(output, new Point(output.Width, output.Height), ToolStripDropDownDirection.BelowLeft);
                });
            };
            Disposed += delegate { menu.Dispose(); if (icon.Image != null) icon.Image.Dispose(); };
            center.AccessibleName = "Center stereo balance";
            center.Paint += delegate(object sender, PaintEventArgs e)
            {
                int x = center.ClientSize.Width / 2, y = center.ClientSize.Height / 2;
                int radius = Math.Max(5, center.Font.Height / 3);
                using (var pen = new Pen(center.Enabled ? center.ForeColor : Palette.Muted, 1.1f))
                {
                    e.Graphics.DrawLine(pen, x - radius, y, x + radius, y);
                    e.Graphics.DrawLines(pen, new[] { new Point(x - radius + 3, y - 3), new Point(x - radius, y), new Point(x - radius + 3, y + 3) });
                    e.Graphics.DrawLines(pen, new[] { new Point(x + radius - 3, y - 3), new Point(x + radius, y), new Point(x + radius - 3, y + 3) });
                }
            };
            left.AccessibleName = "Left only";
            right.AccessibleName = "Right only";
            SetStereoAvailable(s.CanPan);
            SyncVolume(s.Volume);
            pan.Value = Math.Max(-100, Math.Min(100, (int)Math.Round(initialPan * 100)));
            volume.Scroll += delegate { percent.Text = volume.Value + "%"; onVolume(s.ProcessName, volume.Value / 100f); };
            Action<int, int> set = (value, selection) =>
            {
                pan.Value = value;
                SetLock(selection);
                onPan(s.ProcessName, value / 100f);
            };
            pan.Scroll += delegate { set(Math.Abs(pan.Value) <= 5 ? 0 : pan.Value, 0); };
            left.Click += delegate { set(locked < 0 ? 0 : -100, locked < 0 ? 0 : -1); };
            right.Click += delegate { set(locked > 0 ? 0 : 100, locked > 0 ? 0 : 1); };
            center.Click += delegate { set(0, 0); };
            left.BackColor = right.BackColor = center.BackColor = Palette.Background;
            Controls.AddRange(new Control[] { name, icon, output, speaker, percent, volume, left, pan, right, center });
            Resize += delegate { Palette.Round(this, Height - 6, 9); Arrange(); };
            ScaleRow();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Palette.DrawRounded(e.Graphics, appBadge, 6, Color.Transparent, Palette.Border);
            Palette.DrawRounded(e.Graphics, volumeBadge, 6, Color.Transparent, Palette.Border);
        }

        private void SetLock(int selection)
        {
            locked = selection;
            left.ForeColor = locked < 0 ? Palette.Background : Palette.Text;
            right.ForeColor = locked > 0 ? Palette.Background : Palette.Text;
            left.BackColor = locked < 0 ? Palette.Accent : Palette.Background;
            right.BackColor = locked > 0 ? Palette.Accent : Palette.Background;
        }

        private void SetStereoAvailable(bool available)
        {
            stereo = available;
            pan.Enabled = left.Enabled = right.Enabled = center.Enabled = available;
            center.AccessibleName = available ? "Center stereo balance" : "Center unavailable for this audio session";
            if (!available && locked != 0) SetLock(0);
        }

        private void UpdateOutput(string deviceName)
        {
            string caption = deviceName ?? "Output";
            string label = caption + "  ▾";
            if (output.Text == label) return;
            output.Text = label;
            output.AccessibleName = "Output device: " + caption;
            ArrangeOutput();
        }

        private void AddRoute(ToolStripDropDown menu, Session session, string label, string id, bool selected)
        {
            string marker = selected ? "✓  " : "     ";
            var option = new ToolStripMenuItem(marker + label.Replace("&", "&&"))
            {
                Checked = selected,
                AccessibleName = label,
                Padding = new Padding(6, 4, 8, 4)
            };
            option.Click += delegate
            {
                try
                {
                    if (session.IsSystem) Audio.SetDefault(id);
                    else AppRouting.Set(session.ProcessId, id);
                    if (RouteChanged != null) RouteChanged(session.IsSystem ? 0 : session.ProcessId);
                }
                catch (Exception ex) { MessageBox.Show(FindForm(), ex.Message, "Change app output"); }
            };
            menu.Items.Add(option);
        }

        private static Bitmap MakeSystemIcon()
        {
            var bitmap = new Bitmap(20, 20);
            using (var graphics = Graphics.FromImage(bitmap))
            using (var pen = new Pen(Palette.Text, 1.4f))
            {
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                graphics.DrawRectangle(pen, 4, 2, 11, 15);
                graphics.DrawEllipse(pen, 7, 5, 5, 4);
                graphics.DrawEllipse(pen, 6, 10, 7, 5);
            }
            return bitmap;
        }

        public void SyncVolume(float actual)
        {
            if (volume.Capture) return;
            int value = Math.Max(0, Math.Min(100, (int)Math.Round(actual * 100)));
            if (volume.Value != value) volume.Value = value;
            string label = value + "%";
            if (percent.Text != label) percent.Text = label;
        }

        public void Sync(Session session, string outputName, List<AudioDevice> devices, string preferred)
        {
            current = session;
            availableOutputs = devices;
            outputPreference = preferred;
            UpdateOutput(outputName);
            if (stereo != session.CanPan) SetStereoAvailable(session.CanPan);
            SyncVolume(session.Volume);
            if (stereo && !pan.Capture)
            {
                int level = Math.Max(-100, Math.Min(100, (int)Math.Round(session.Pan * 100)));
                if (pan.Value != level) pan.Value = level;
                if (locked != 0 && level != locked * 100) SetLock(0);
            }
        }

        public void ScaleRow()
        {
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            nameWidth = TextRenderer.MeasureText(name.Text, Font, Size.Empty, flags).Width + 1;
            nameGap = Math.Max(6, (TextRenderer.MeasureText("A    A", Font, Size.Empty, flags).Width -
                TextRenderer.MeasureText("AA", Font, Size.Empty, flags).Width));
            percentWidth = Math.Max(38, TextRenderer.MeasureText("100%", Font).Width + 7);
            buttonWidth = Math.Max(23, TextRenderer.MeasureText("↔", Font, Size.Empty, flags).Width + 8);
            controlLine = Math.Max(26, TextRenderer.MeasureText("100%", Font).Height + 8);
            rowHeight = 2 * controlLine + Math.Max(20, controlLine - 5) + 6;
            if (Height != rowHeight + 8) Height = rowHeight + 8;
            else Arrange();
        }

        private void Arrange()
        {
            int w = ClientSize.Width;
            int textHeight = controlLine;
            int nameSize = Math.Max(1, Math.Min(nameWidth, w - 41 - nameGap - 48));
            appBadge = new Rectangle(5, 4, 29 + nameSize, textHeight - 3);
            icon.SetBounds(11, appBadge.Top + (appBadge.Height - 14) / 2, 14, 14);
            name.SetBounds(29, appBadge.Top + 1, nameSize, appBadge.Height - 2);
            ArrangeOutput();
            int y = textHeight + 2;
            int pct = percentWidth;
            int start = 26 + pct;
            int button = buttonWidth;
            int trackSpace = Math.Max(24, w - start - 2 * button - 8);
            int volumeWidth = trackSpace * 45 / 100;
            speaker.SetBounds(7, y + (textHeight - 15) / 2, 15, 15);
            volumeBadge = new Rectangle(23, y + 2, pct, textHeight - 4);
            percent.SetBounds(volumeBadge.X + 2, volumeBadge.Y + 1, volumeBadge.Width - 4, volumeBadge.Height - 2);
            volume.SetBounds(start, y, volumeWidth, textHeight);
            int l = start + volumeWidth + 3;
            left.SetBounds(l, y, button, textHeight);
            pan.SetBounds(left.Right, y, trackSpace - volumeWidth, textHeight);
            right.SetBounds(pan.Right, y, button, textHeight);
            int centerHeight = Math.Max(20, textHeight - 5);
            int footerTop = pan.Bottom;
            int footerBottom = Height - 7;
            center.SetBounds(pan.Left + (pan.Width - button) / 2,
                footerTop + Math.Max(0, (footerBottom - footerTop - centerHeight) / 2), button, centerHeight);
            Invalidate();
        }

        private void ArrangeOutput()
        {
            int rightEdge = ClientSize.Width - 5;
            int available = Math.Max(1, rightEdge - appBadge.Right - nameGap);
            int desired = TextRenderer.MeasureText(output.Text, output.Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 12;
            int width = Math.Min(available, desired);
            output.SetBounds(rightEdge - width, 2, width, controlLine);
        }

        private sealed class Speaker : Control
        {
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(Palette.Text))
                using (var pen = new Pen(Palette.Text, 1.2f))
                {
                    e.Graphics.FillPolygon(brush, new[] { new Point(0,5), new Point(3,5), new Point(7,2), new Point(7,13), new Point(3,10), new Point(0,10) });
                    e.Graphics.DrawArc(pen, 5, 3, 8, 9, -55, 110);
                    e.Graphics.DrawArc(pen, 4, 0, 12, 15, -48, 96);
                }
            }
        }
    }

    internal sealed class Session
    {
        public string Key, ProcessName, DisplayName, ExecutablePath, DeviceName, DeviceId;
        public string AppModelId, OwnerProcessName, PresentationPath;
        public int ProcessId, OwnerProcessId;
        public float Volume, Pan;
        public bool Muted, IsSystem, CanPan, Active, DefaultDevice;
        public string AppKey
        {
            get
            {
                if (IsSystem) return "system";
                if (!String.IsNullOrEmpty(AppModelId)) return "app:" + AppModelId;
                var path = PresentationPath ?? ExecutablePath;
                return String.IsNullOrEmpty(path) ? "pid:" + ProcessId : "exe:" + path;
            }
        }
        public string BalanceKey { get { return String.IsNullOrEmpty(AppModelId) ? (OwnerProcessName ?? ProcessName) : AppKey; } }
        private ISimpleAudioVolume simple;
        public bool HasVolumeControl { get { return simple != null; } }
        private IChannelAudioVolume channels;
        private uint channelCount;
        public void ReadLevels(out float volume, out bool muted)
        {
            Marshal.ThrowExceptionForHR(simple.GetMasterVolume(out volume));
            Marshal.ThrowExceptionForHR(simple.GetMute(out muted));
        }
        public void SetVolume(float value) { Guid context = Guid.Empty; Marshal.ThrowExceptionForHR(simple.SetMasterVolume(Math.Max(0, Math.Min(1, value)), ref context)); Marshal.ThrowExceptionForHR(simple.GetMasterVolume(out Volume)); }
        public void SetMute(bool value) { Guid context = Guid.Empty; Marshal.ThrowExceptionForHR(simple.SetMute(value, ref context)); Marshal.ThrowExceptionForHR(simple.GetMute(out Muted)); }
        public void SetPan(float pan)
        {
            if (!CanPan) throw new InvalidOperationException("This session does not expose two stereo channels.");
            pan = Math.Max(-1, Math.Min(1, pan));
            float[] levels = { pan > 0 ? 1f - pan : 1f, pan < 0 ? 1f + pan : 1f };
            Guid context = Guid.Empty;
            Marshal.ThrowExceptionForHR(channels.SetAllVolumes(2, levels, ref context));
            Pan = pan;
        }
        public static Session From(IAudioSessionControl2 control, WindowsAppIdentity identity)
        {
            var s = new Session();
            try
            {
                uint pid;
                Marshal.ThrowExceptionForHR(control.GetProcessId(out pid));
                s.ProcessId = (int)pid;
                s.IsSystem = pid == 0 || control.IsSystemSoundsSession() == 0;
                identity.Resolve(s);
                s.Key = s.ProcessId.ToString() + ":" + Guid.NewGuid().ToString("N");
                string id; Marshal.ThrowExceptionForHR(control.GetSessionInstanceIdentifier(out id)); if (!String.IsNullOrEmpty(id)) s.Key = id;
                s.simple = (ISimpleAudioVolume)control;
                Marshal.ThrowExceptionForHR(s.simple.GetMasterVolume(out s.Volume)); Marshal.ThrowExceptionForHR(s.simple.GetMute(out s.Muted));
                try
                {
                    s.channels = (IChannelAudioVolume)control;
                    Marshal.ThrowExceptionForHR(s.channels.GetChannelCount(out s.channelCount)); s.CanPan = s.channelCount == 2;
                    if (s.CanPan)
                    {
                        float l, r;
                        Marshal.ThrowExceptionForHR(s.channels.GetChannelVolume(0, out l));
                        Marshal.ThrowExceptionForHR(s.channels.GetChannelVolume(1, out r));
                        s.Pan = l >= r ? (l == 0 ? 0 : r / l - 1) : 1 - l / r;
                    }
                }
                catch (Exception ex) { s.CanPan = false; Audio.Log("Read stereo channels", ex); }
            }
            catch (Exception ex) { Audio.Log("Read session", ex); throw; }
            return s;
        }
    }

    internal static class AppRouting
    {
        // Both AudioPolicyConfig versions have 19 methods between IInspectable
        // and the persisted endpoint methods. See EarTrumpet's MMDeviceAPI interop.
        private static readonly Guid[] FactoryIds = {
            new Guid("ab3d4648-e242-459f-b02f-541c70306324"),
            new Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258")
        };
        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string value, uint length, out IntPtr result);
        [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);
        [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ReadRoute(IntPtr self, uint pid, EDataFlow flow, ERole role, out IntPtr endpoint);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int WriteRoute(IntPtr self, uint pid, EDataFlow flow, ERole role, IntPtr endpoint);

        public static string EndpointPath(string id, EDataFlow flow = EDataFlow.Render)
        {
            string category = flow == EDataFlow.Capture
                ? "#{2eef81be-33fa-4800-9670-1cd474972c3f}"
                : "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
            return @"\\?\SWD#MMDEVAPI#" + id + category;
        }

        private static IntPtr MakeString(string value)
        {
            IntPtr result;
            Marshal.ThrowExceptionForHR(WindowsCreateString(value, (uint)value.Length, out result));
            return result;
        }

        private static IntPtr OpenFactory()
        {
            IntPtr name = MakeString("Windows.Media.Internal.AudioPolicyConfig");
            try
            {
                int error = 0;
                foreach (var candidate in FactoryIds)
                {
                    var iid = candidate;
                    IntPtr factory;
                    error = RoGetActivationFactory(name, ref iid, out factory);
                    if (error >= 0 && factory != IntPtr.Zero) return factory;
                }
                Marshal.ThrowExceptionForHR(error);
                throw new InvalidOperationException("Windows audio routing is unavailable.");
            }
            finally { WindowsDeleteString(name); }
        }

        private static IntPtr Slot(IntPtr factory, int index)
        {
            return Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), index * IntPtr.Size);
        }

        private static string Read(IntPtr factory, int processId, ERole role, EDataFlow flow)
        {
            var read = (ReadRoute)Marshal.GetDelegateForFunctionPointer(Slot(factory, 26), typeof(ReadRoute));
            IntPtr endpoint;
            int result = read(factory, (uint)processId, flow, role, out endpoint);
            try
            {
                // ERROR_NOT_FOUND and E_NOTFOUND both mean no preference exists.
                if (result == unchecked((int)0x80070490) || result == unchecked((int)0x8002802B)) return null;
                Marshal.ThrowExceptionForHR(result);
                if (endpoint == IntPtr.Zero) return null;
                uint length;
                IntPtr value = WindowsGetStringRawBuffer(endpoint, out length);
                return Marshal.PtrToStringUni(value, (int)length);
            }
            finally { WindowsDeleteString(endpoint); }
        }

        public static string Get(int processId, EDataFlow flow = EDataFlow.Render)
        {
            IntPtr factory = OpenFactory();
            try { return Read(factory, processId, ERole.Multimedia, flow); }
            finally { Marshal.Release(factory); }
        }

        private static readonly ERole[] Roles = { ERole.Multimedia, ERole.Console, ERole.Communications };

        public static string Signature(int processId, out string output)
        {
            IntPtr factory = OpenFactory();
            output = null;
            try
            {
                var values = new List<string>();
                foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
                    foreach (var role in Roles)
                    {
                        string value = Read(factory, processId, role, flow);
                        if (flow == EDataFlow.Render && role == ERole.Multimedia) output = value;
                        values.Add(value);
                    }
                return String.Join("|", values.ToArray());
            }
            finally { Marshal.Release(factory); }
        }

        public static void Set(int processId, string deviceId, EDataFlow flow = EDataFlow.Render)
        {
            // Confirm the session's process still exists before changing its policy.
            using (var process = Process.GetProcessById(processId))
                if (process.HasExited) throw new InvalidOperationException("This app has closed.");
            IntPtr factory = OpenFactory();
            IntPtr endpoint = IntPtr.Zero;
            try
            {
                if (deviceId != null) endpoint = MakeString(EndpointPath(deviceId, flow));
                var write = (WriteRoute)Marshal.GetDelegateForFunctionPointer(Slot(factory, 25), typeof(WriteRoute));
                var previous = new string[Roles.Length];
                for (int i = 0; i < Roles.Length; i++) previous[i] = Read(factory, processId, Roles[i], flow);
                int completed = 0;
                try
                {
                    for (; completed < Roles.Length; completed++)
                        Marshal.ThrowExceptionForHR(write(factory, (uint)processId, flow, Roles[completed], endpoint));
                }
                catch
                {
                    for (int i = completed - 1; i >= 0; i--)
                    {
                        IntPtr prior = String.IsNullOrEmpty(previous[i]) ? IntPtr.Zero : MakeString(previous[i]);
                        try { write(factory, (uint)processId, flow, Roles[i], prior); }
                        finally { WindowsDeleteString(prior); }
                    }
                    throw;
                }
            }
            finally { WindowsDeleteString(endpoint); Marshal.Release(factory); }
        }
    }

    internal static class Audio
    {
        private const int CLSCTX_ALL = 23;
        private static readonly Guid IID_AudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        private static readonly Guid IID_PolicyConfig = new Guid("F8679F50-850A-41CF-9C72-430F290290C8");
        private static readonly Guid CLSID_PolicyConfig = new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

        public static List<Session> GetSessions()
        {
            return GetSessions(GetDevices());
        }
        public static List<Session> GetSessions(List<AudioDevice> outputs)
        {
            var result = new List<Session>();
            Session system = null;
            var identity = new WindowsAppIdentity();
            foreach (var output in outputs)
            {
                try
                {
                    foreach (var session in GetDeviceSessions(output, identity))
                    {
                        if (session.IsSystem)
                        {
                            if (output.IsDefault && (system == null || (session.Active && !system.Active)))
                                system = session;
                            continue;
                        }
                        result.Add(session);
                    }
                }
                catch (Exception ex) { Log("Enumerate " + output.Name, ex); }
            }
            if (system != null) result.Add(system);
            result.Sort(delegate(Session a, Session b) { int x = String.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase); return x != 0 ? x : a.ProcessId.CompareTo(b.ProcessId); });
            return result;
        }
        public static List<Session> SelectMixerSessions(List<Session> sessions)
        {
            var groups = new Dictionary<string, List<Session>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<List<Session>>();
            foreach (var session in sessions)
            {
                List<Session> group;
                if (!groups.TryGetValue(session.AppKey, out group))
                {
                    group = new List<Session>();
                    groups.Add(session.AppKey, group);
                    order.Add(group);
                }
                group.Add(session);
            }
            var result = new List<Session>();
            foreach (var group in order)
            {
                bool playing = group.Exists(session => session.Active);
                var candidates = group.FindAll(session => session.Active == playing);
                Session selected = candidates[0];
                if (candidates.Exists(session => session.DeviceId != selected.DeviceId))
                {
                    string preferred = null;
                    try { preferred = AppRouting.Get(selected.ProcessId); }
                    catch (COMException) { }
                    var match = String.IsNullOrEmpty(preferred) ? null : candidates.Find(session =>
                        String.Equals(AppRouting.EndpointPath(session.DeviceId), preferred, StringComparison.OrdinalIgnoreCase));
                    selected = match ?? candidates.Find(session => session.DefaultDevice) ?? selected;
                }
                result.Add(selected);
            }
            return result;
        }

        public static AudioDevice ResolveOutput(List<AudioDevice> devices, string preference)
        {
            if (String.IsNullOrEmpty(preference)) return devices.Find(device => device.IsDefault);
            return devices.Find(device => String.Equals(AppRouting.EndpointPath(device.Id), preference, StringComparison.OrdinalIgnoreCase));
        }
        private static List<Session> GetDeviceSessions(AudioDevice output, WindowsAppIdentity identity)
        {
            var result = new List<Session>();
            IMMDevice device = null; IAudioSessionManager2 manager = null; IAudioSessionEnumerator enumerator = null;
            IMMDeviceEnumerator enumr = null;
            try
            {
                enumr = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                Marshal.ThrowExceptionForHR(enumr.GetDevice(output.Id, out device));
                object obj; Guid managerId = IID_AudioSessionManager2; Marshal.ThrowExceptionForHR(device.Activate(ref managerId, CLSCTX_ALL, IntPtr.Zero, out obj));
                manager = (IAudioSessionManager2)obj; Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out enumerator));
                int count; Marshal.ThrowExceptionForHR(enumerator.GetCount(out count));
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl c = null;
                    try
                    {
                        Marshal.ThrowExceptionForHR(enumerator.GetSession(i, out c));
                        var c2 = (IAudioSessionControl2)c;
                        AudioSessionState state;
                        Marshal.ThrowExceptionForHR(c2.GetState(out state));
                        if (state == AudioSessionState.Expired) continue;
                        Session s = Session.From(c2, identity);
                        s.Key = output.Id + "|" + s.Key;
                        s.DeviceName = output.Name;
                        s.DeviceId = output.Id;
                        s.DefaultDevice = output.IsDefault;
                        s.Active = state == AudioSessionState.Active;
                        if (s.HasVolumeControl) result.Add(s);
                    }
                    catch (Exception ex) { Log("Enumerate session", ex); }
                    // All interface casts share the same RCW. Session retains it.
                    // Releasing c here invalidates simple and channels immediately.
                    // Let managed lifetime release session RCWs after the last owner.
                }
                result.Sort(delegate(Session a, Session b) { int x = String.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase); return x != 0 ? x : a.ProcessId.CompareTo(b.ProcessId); });
            }
            finally
            {
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
                if (manager != null) Marshal.ReleaseComObject(manager);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumr != null) Marshal.ReleaseComObject(enumr);
            }
            return result;
        }
        public static void Log(string operation, Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoundStage");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "errors.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1048576) File.WriteAllText(path, "");
                File.AppendAllText(path, DateTime.Now.ToString("s") + " " + operation + ": " + ex + Environment.NewLine);
            }
            catch { }
        }
        public static string GetMasterDefaults()
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                var ids = new List<string>();
                foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
                {
                    foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
                        ids.Add(GetDefaultId(enumerator, flow, role));
                    // Capture gain can change automatically during a call.
                    if (flow == EDataFlow.Render) ids.Add(GetMasterLevel(enumerator, flow));
                }
                return String.Join("|", ids.ToArray());
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }

        private static string GetMasterLevel(IMMDeviceEnumerator enumerator, EDataFlow flow)
        {
            IMMDevice endpoint;
            int result = enumerator.GetDefaultAudioEndpoint(flow, ERole.Multimedia, out endpoint);
            try
            {
                if (result < 0 || endpoint == null) return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object activated;
                if (endpoint.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out activated) < 0 || activated == null) return null;
                try
                {
                    var volume = (IAudioEndpointVolume)activated;
                    float level;
                    bool muted;
                    if (volume.GetMasterVolumeLevelScalar(out level) < 0 || volume.GetMute(out muted) < 0) return null;
                    return Math.Round(level, 4).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + muted;
                }
                finally { Marshal.ReleaseComObject(activated); }
            }
            finally { if (endpoint != null) Marshal.ReleaseComObject(endpoint); }
        }

        public static void SetMixerEndpointVolume(string id, float value)
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice endpoint = null;
            object activated = null;
            try
            {
                Marshal.ThrowExceptionForHR(enumerator.GetDevice(id, out endpoint));
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                Marshal.ThrowExceptionForHR(endpoint.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out activated));
                var volume = (IAudioEndpointVolume)activated;
                Marshal.ThrowExceptionForHR(volume.SetMasterVolumeLevelScalar(value, IntPtr.Zero));
            }
            finally
            {
                if (activated != null) Marshal.ReleaseComObject(activated);
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                Marshal.ReleaseComObject(enumerator);
            }
        }

        private static string GetDefaultId(IMMDeviceEnumerator enumerator, EDataFlow flow, ERole role)
        {
            IMMDevice endpoint;
            int result = enumerator.GetDefaultAudioEndpoint(flow, role, out endpoint);
            try
            {
                if (result == unchecked((int)0x80070490)) return null;
                Marshal.ThrowExceptionForHR(result);
                if (endpoint == null) return null;
                string id;
                Marshal.ThrowExceptionForHR(endpoint.GetId(out id));
                return id;
            }
            finally { if (endpoint != null) Marshal.ReleaseComObject(endpoint); }
        }

        public static List<AudioDevice> GetDevices(EDataFlow flow = EDataFlow.Render)
        {
            var list = new List<AudioDevice>(); IMMDeviceCollection collection = null; IMMDeviceEnumerator en = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                Marshal.ThrowExceptionForHR(en.EnumAudioEndpoints(flow, DeviceState.Active, out collection));
                uint count; collection.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice d = null; try { collection.Item(i, out d); string id; d.GetId(out id); string name = GetDeviceName(d); list.Add(new AudioDevice { Id = id, Name = name }); }
                    finally { if (d != null) Marshal.ReleaseComObject(d); }
                }
                string defaultId = GetDefaultId(en, flow, ERole.Multimedia);
                foreach (var d in list) d.IsDefault = d.Id == defaultId;
            }
            finally { if (collection != null) Marshal.ReleaseComObject(collection); if (en != null) Marshal.ReleaseComObject(en); }
            return list;
        }
        private static string GetDeviceName(IMMDevice d)
        {
            IPropertyStore store = null;
            try
            {
                d.OpenPropertyStore(0, out store); PROPERTYKEY key = new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
                PROPVARIANT value; store.GetValue(ref key, out value); string name = value.GetString(); value.Clear(); return String.IsNullOrEmpty(name) ? "Audio output" : name;
            }
            catch { return "Audio output"; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }
        public static void SetDefault(string id)
        {
            object obj = null;
            try
            {
                Type t = Type.GetTypeFromCLSID(CLSID_PolicyConfig, true); obj = Activator.CreateInstance(t); var policy = (IPolicyConfig)obj;
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, ERole.Console));
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, ERole.Multimedia));
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, ERole.Communications));
            }
            finally { if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj); }
        }
    }
    internal sealed class AudioDevice
    {
        public string Id, Name;
        public bool IsDefault;
        public override string ToString() { return Name; }
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, IntPtr context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    internal enum EDataFlow { Render, Capture, All }
    internal enum ERole { Console, Multimedia, Communications }
    internal enum DeviceState { Active = 1, Disabled = 2, NotPresent = 4, Unplugged = 8, All = 15 }
    internal enum AudioSessionState { Inactive, Active, Expired }

    [StructLayout(LayoutKind.Sequential)] internal struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    // The native union includes two pointers on x64 (24 bytes including its header).
    // A 16-byte declaration corrupts memory when GetValue writes the full structure.
    [StructLayout(LayoutKind.Explicit, Size = 24)] internal struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt; [FieldOffset(8)] private IntPtr pointer;
        public string GetString() { return vt == 31 && pointer != IntPtr.Zero ? Marshal.PtrToStringUni(pointer) : null; }
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT p);
        public void Clear() { PropVariantClear(ref this); }
    }
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] internal class MMDeviceEnumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow flow, DeviceState mask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr callback);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr callback);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IMMDeviceCollection
    { [PreserveSig] int GetCount(out uint count); [PreserveSig] int Item(uint index, out IMMDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsctx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out DeviceState state);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IPropertyStore
    { [PreserveSig] int GetCount(out uint count); [PreserveSig] int GetAt(uint index, out PROPERTYKEY key); [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value); [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value); [PreserveSig] int Commit(); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(ref Guid guid, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(ref Guid guid, uint flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator enumerator);
        [PreserveSig] int RegisterSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string session, IntPtr notification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr notification);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IAudioSessionEnumerator
    { [PreserveSig] int GetCount(out int count); [PreserveSig] int GetSession(int index, out IAudioSessionControl control); }
    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out AudioSessionState state); [PreserveSig] int GetDisplayName(out IntPtr name); [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath(out IntPtr path); [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid grouping); [PreserveSig] int SetGroupingParam(ref Guid grouping, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification); [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out AudioSessionState state); [PreserveSig] int GetDisplayName(out IntPtr name); [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath(out IntPtr path); [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid grouping); [PreserveSig] int SetGroupingParam(ref Guid grouping, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification); [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id); [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSoundsSession(); [PreserveSig] int SetDuckingPreference(bool optOut);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface ISimpleAudioVolume
    // Order must match Audioclient.h, not the alphabetical documentation index.
    { [PreserveSig] int SetMasterVolume(float level, ref Guid context); [PreserveSig] int GetMasterVolume(out float level); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute); }
    [ComImport, Guid("1C158861-B533-4B30-B1CF-E853E51C59B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IChannelAudioVolume
    { [PreserveSig] int GetChannelCount(out uint count); [PreserveSig] int SetChannelVolume(uint index, float level, ref Guid context); [PreserveSig] int GetChannelVolume(uint index, out float level); [PreserveSig] int SetAllVolumes(uint count, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] levels, ref Guid context); [PreserveSig] int GetAllVolumes(uint count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] levels); }
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] internal interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int defaults, IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr defaultPeriod, IntPtr minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, ERole role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }
}
