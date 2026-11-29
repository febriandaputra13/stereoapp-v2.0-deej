using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using System.Xml;

namespace SoundStage
{
    internal sealed class MixerMapping
    {
        public const int Limit = 64;
        public string Port = "";
        public bool Initialized;
        public int Noise = 2;
        public Size WindowSize;
        public Size MainWindowSize;
        public int CloseMode, Zoom = 100;
        public bool StartHidden;
        public readonly Dictionary<string, float> Pans = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public readonly List<List<string>> Sliders = new List<List<string>>();

        public static MixerMapping Load(string path)
        {
            var result = new MixerMapping();
            if (!File.Exists(path)) return result;
            using (var reader = XmlReader.Create(path, new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 262144 }))
            {
                var doc = new XmlDocument { XmlResolver = null };
                doc.Load(reader);
                var root = doc.DocumentElement;
                if (root == null || root.Name != "mixer") throw new InvalidDataException("Invalid Mixer settings.");
                result.Port = root.GetAttribute("port");
                if (!MixerSerial.ValidPort(result.Port)) result.Port = "";
                result.Initialized = root.GetAttribute("initialized") == "true";
                int noise;
                if (Int32.TryParse(root.GetAttribute("noise"), out noise) && noise >= 1 && noise <= 3) result.Noise = noise;
                int width, height;
                if (Int32.TryParse(root.GetAttribute("width"), out width) && Int32.TryParse(root.GetAttribute("height"), out height) &&
                    width >= 510 && height >= 330)
                    result.WindowSize = new Size(width, height);
                if (Int32.TryParse(root.GetAttribute("mainWidth"), out width) && Int32.TryParse(root.GetAttribute("mainHeight"), out height) &&
                    width >= 250 && height >= 130)
                    result.MainWindowSize = new Size(width, height);
                int option;
                if (Int32.TryParse(root.GetAttribute("closeMode"), out option)) result.CloseMode = Math.Max(0, Math.Min(2, option));
                if (Int32.TryParse(root.GetAttribute("zoom"), out option)) result.Zoom = Math.Max(60, Math.Min(275, option));
                result.StartHidden = root.GetAttribute("startHidden") == "true";
                foreach (XmlElement pan in root.SelectNodes("pan"))
                {
                    float value;
                    string app = pan.GetAttribute("app");
                    if (app.Length != 0 && Single.TryParse(pan.InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                        !Single.IsNaN(value)) result.Pans[app] = Math.Max(-1, Math.Min(1, value));
                }
                foreach (XmlElement slider in root.SelectNodes("slider"))
                {
                    if (result.Sliders.Count >= Limit) break;
                    var targets = new List<string>();
                    foreach (XmlElement target in slider.SelectNodes("target"))
                    {
                        if (targets.Count >= Limit) break;
                        string name = target.InnerText.Trim();
                        if (name.Length > 0 && name.Length <= 256 && !targets.Exists(t => Same(t, name))) targets.Add(name);
                    }
                    result.Sliders.Add(targets);
                }
            }
            return result;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            using (var writer = XmlWriter.Create(temporary, new XmlWriterSettings { Indent = true }))
            {
                writer.WriteStartElement("mixer");
                writer.WriteAttributeString("port", Port);
                writer.WriteAttributeString("initialized", Initialized ? "true" : "false");
                writer.WriteAttributeString("noise", Noise.ToString(CultureInfo.InvariantCulture));
                if (!WindowSize.IsEmpty)
                {
                    writer.WriteAttributeString("width", WindowSize.Width.ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("height", WindowSize.Height.ToString(CultureInfo.InvariantCulture));
                }
                if (!MainWindowSize.IsEmpty)
                {
                    writer.WriteAttributeString("mainWidth", MainWindowSize.Width.ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("mainHeight", MainWindowSize.Height.ToString(CultureInfo.InvariantCulture));
                }
                writer.WriteAttributeString("closeMode", CloseMode.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("zoom", Zoom.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("startHidden", StartHidden ? "true" : "false");
                foreach (var targets in Sliders)
                {
                    writer.WriteStartElement("slider");
                    foreach (string target in targets) writer.WriteElementString("target", target);
                    writer.WriteEndElement();
                }
                foreach (var pan in Pans)
                {
                    writer.WriteStartElement("pan");
                    writer.WriteAttributeString("app", pan.Key);
                    writer.WriteString(pan.Value.ToString("0.000", CultureInfo.InvariantCulture));
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

        public static bool Same(string left, string right)
        {
            return String.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class MixerFrame
    {
        public readonly string Port;
        public readonly int Baud, Connection;
        public readonly int[] Values;
        public MixerFrame(string port, int baud, int connection, int[] values)
        {
            Port = port; Baud = baud; Connection = connection; Values = values;
        }
    }

    internal sealed class HardwareSliderValues
    {
        private int connection = -1;
        private int[] previous = new int[0];

        public void Reapply() { connection = -1; }

        public void Remap(MixerMapping before, MixerMapping after)
        {
            if (before == null) { Reapply(); return; }
            for (int i = 0; i < Math.Min(previous.Length, after.Sliders.Count); i++)
            {
                if (i >= before.Sliders.Count || !SameTargets(before.Sliders[i], after.Sliders[i]))
                    previous[i] = -100;
            }
        }

        private static bool SameTargets(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!MixerMapping.Same(a[i], b[i])) return false;
            return true;
        }

        public List<KeyValuePair<int, float>> Read(MixerFrame frame, MixerMapping mapping)
        {
            if (frame.Connection != connection || previous.Length != frame.Values.Length)
            {
                connection = frame.Connection;
                previous = new int[frame.Values.Length];
                for (int i = 0; i < previous.Length; i++) previous[i] = -100;
            }
            var result = new List<KeyValuePair<int, float>>();
            int count = Math.Min(frame.Values.Length, mapping.Sliders.Count);
            for (int i = 0; i < count; i++)
            {
                int percent = frame.Values[i] * 100 / 1023;
                if (Math.Abs(percent - previous[i]) < mapping.Noise + 1 &&
                    (percent == previous[i] || (percent != 0 && percent != 100))) continue;
                previous[i] = percent;
                if (mapping.Sliders[i].Count > 0)
                    result.Add(new KeyValuePair<int, float>(i, percent / 100f));
            }
            return result;
        }
    }

    internal sealed class MixerSerial : IDisposable
    {
        private static readonly int[] BaudRates = { 9600, 115200, 57600, 38400, 19200, 230400, 4800, 2400, 250000, 500000, 1000000 };
        private readonly Thread reader;
        private volatile bool stopping;
        private volatile string selectedPort;
        private volatile MixerFrame current;
        private int connection;
        private string recentPort;
        private int recentBaud = 9600;
        public MixerFrame Current { get { return current; } }

        public MixerSerial(string port)
        {
            selectedPort = port;
            reader = new Thread(ReadPorts) { IsBackground = true, Name = "StereoApp serial mixer" };
            reader.Start();
        }

        public void SelectPort(string port)
        {
            if (MixerMapping.Same(port, selectedPort)) return;
            current = null;
            selectedPort = port;
        }

        public static bool ValidPort(string port)
        {
            int number;
            return String.IsNullOrEmpty(port) ||
                port.StartsWith("COM", StringComparison.OrdinalIgnoreCase) &&
                Int32.TryParse(port.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;
        }

        public static string[] Ports()
        {
            var result = Array.FindAll(SerialPort.GetPortNames(), name => !String.IsNullOrEmpty(name) && ValidPort(name));
            Array.Sort(result, (a, b) => Int32.Parse(a.Substring(3)).CompareTo(Int32.Parse(b.Substring(3))));
            return result;
        }

        private string[] ProbePorts(string[] ports)
        {
            var bluetooth = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usb = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var map = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
            {
                if (map != null)
                    foreach (string name in map.GetValueNames())
                    {
                        string port = map.GetValue(name) as string;
                        if (port == null) continue;
                        if (name.IndexOf("Bth", StringComparison.OrdinalIgnoreCase) >= 0) bluetooth.Add(port);
                        else if (name.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0) usb.Add(port);
                    }
            }
            // Opening an outgoing Bluetooth port can block while Windows tries to pair it.
            // USB controllers take priority. Bluetooth ports remain in the manual picker.
            var ordered = new List<string>(ports);
            if (usb.Count > 0) ordered.RemoveAll(port => bluetooth.Contains(port));
            ordered.Sort((a, b) => PortPriority(a, usb, bluetooth).CompareTo(PortPriority(b, usb, bluetooth)));
            return ordered.ToArray();
        }

        private int PortPriority(string port, HashSet<string> usb, HashSet<string> bluetooth)
        {
            if (MixerMapping.Same(port, recentPort)) return 0;
            if (usb.Contains(port)) return 1;
            return bluetooth.Contains(port) ? 3 : 2;
        }

        public static int[] ParseFrame(string line)
        {
            if (line.Length == 0 || line.Length > MixerMapping.Limit * 5) return null;
            string[] readings = line.TrimEnd('\r').Split('|');
            if (readings.Length > MixerMapping.Limit) return null;
            var values = new int[readings.Length];
            for (int i = 0; i < readings.Length; i++)
            {
                if (readings[i].Length < 1 || readings[i].Length > 4 ||
                    !Int32.TryParse(readings[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i]) ||
                    values[i] < 0 || values[i] > 1023) return null;
            }
            return values;
        }

        private void ReadPorts()
        {
            while (!stopping)
            {
                try
                {
                    string choice = selectedPort;
                    string[] available = Ports();
                    string[] ports = String.IsNullOrEmpty(choice) ? ProbePorts(available) :
                        Array.Exists(available, port => MixerMapping.Same(port, choice)) ? new[] { choice } : new string[0];
                    string topology = String.Join("|", available);
                    if (TryPorts(ports, recentBaud, choice, topology, 430)) continue;
                    if (!ProbeStillCurrent(choice, topology)) continue;
                    foreach (int baud in BaudRates)
                    {
                        if (TryPorts(ports, baud, choice, topology, baud == recentBaud ? 1500 : 600)) break;
                        if (!ProbeStillCurrent(choice, topology)) break;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
                if (!stopping) Thread.Sleep(120);
            }
        }

        private bool ProbeStillCurrent(string choice, string topology)
        {
            return !stopping && choice == selectedPort && (choice.Length != 0 || String.Join("|", Ports()) == topology);
        }

        private bool TryPorts(string[] ports, int baud, string choice, string topology, int timeout)
        {
            foreach (string port in ports)
            {
                if (!ProbeStillCurrent(choice, topology)) break;
                if (ReadPort(port, baud, choice, topology, timeout)) return true;
            }
            return false;
        }

        private bool ReadPort(string name, int baud, string choice, string topology, int timeout)
        {
            bool confirmed = false;
            try
            {
                using (var port = new SerialPort(name, baud, Parity.None, 8, StopBits.One)
                {
                    // Native USB boards such as Leonardo may wait for DTR before sending.
                    DtrEnable = true, RtsEnable = false, Handshake = Handshake.None
                })
                {
                    port.Open();
                    var line = new StringBuilder();
                    bool oversize = false;
                    int width = 0, streak = 0;
                    var idle = System.Diagnostics.Stopwatch.StartNew();
                    var portCheck = System.Diagnostics.Stopwatch.StartNew();
                    while (!stopping && selectedPort == choice && idle.ElapsedMilliseconds < (confirmed ? 750 : timeout))
                    {
                        if (portCheck.ElapsedMilliseconds >= 150)
                        {
                            string[] listed = Ports();
                            if (confirmed ? !Array.Exists(listed, item => MixerMapping.Same(item, name)) :
                                choice.Length == 0 && String.Join("|", listed) != topology) break;
                            portCheck.Restart();
                        }
                        foreach (char ch in port.ReadExisting())
                        {
                            if (ch != '\n')
                            {
                                if (line.Length < MixerMapping.Limit * 5) line.Append(ch);
                                else oversize = true;
                                continue;
                            }
                            int[] values = oversize ? null : ParseFrame(line.ToString());
                            line.Length = 0;
                            oversize = false;
                            if (values == null) { streak = 0; continue; }
                            streak = width == values.Length ? streak + 1 : 1;
                            width = values.Length;
                            if (streak < 3) continue;
                            if (!confirmed)
                            {
                                confirmed = true;
                                recentPort = name;
                                recentBaud = baud;
                                connection++;
                            }
                            if (selectedPort != choice || stopping) break;
                            current = new MixerFrame(name, baud, connection, values);
                            idle.Restart();
                        }
                        Thread.Sleep(5);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            finally { if (confirmed) current = null; }
            return confirmed;
        }

        public void Dispose()
        {
            stopping = true;
            reader.Join(700);
        }
    }

    internal sealed class MixerDialog : Form
    {
        private readonly MixerMapping mapping;
        private readonly MixerSerial serial;
        private readonly Action changed;
        private sealed class BufferedPanel : Panel
        {
            public BufferedPanel() { DoubleBuffered = true; }
        }

        private readonly Panel cards = new BufferedPanel { Dock = DockStyle.Fill };
        private readonly Panel stack = new BufferedPanel();
        private readonly VScrollBar vertical = new VScrollBar { Dock = DockStyle.Right, Visible = false };
        private readonly Button ports = OutlinedButton("");
        private static readonly string[] NoiseLabels = { "Low", "Medium", "High" };
        private readonly Label connection = new Label { AutoEllipsis = true, ForeColor = Palette.Muted };
        private readonly System.Windows.Forms.Timer monitor = new System.Windows.Forms.Timer { Interval = 75 };

        private int rowCount;
        private bool fitting;
        private int viewportHeight = -1;

        public MixerDialog(MixerMapping mapping, MixerSerial serial, Action changed, Action saveSize, Icon icon)
        {
            this.mapping = mapping; this.serial = serial; this.changed = changed;
            Text = "Mixer";
            Icon = icon;
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(510, 330);
            ClientSize = new Size(660, 540);
            if (!mapping.WindowSize.IsEmpty)
            {
                Size work = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
                Size = new Size(Math.Min(mapping.WindowSize.Width, work.Width),
                    Math.Min(mapping.WindowSize.Height, work.Height));
            }
            BackColor = Palette.Background;
            ForeColor = Palette.Text;
            Font = new Font("Segoe UI", 10);
            ShowInTaskbar = false;
            Padding = new Padding(16);
            var top = new Panel { Dock = DockStyle.Top, Height = 116, Width = ClientSize.Width - Padding.Horizontal };
            top.Controls.Add(new Label { Text = "Mixer", Font = new Font("Segoe UI", 22, FontStyle.Bold), AutoSize = true, Location = new Point(0, 0) });
            top.Controls.Add(new Label { Text = "COM port:", TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(0, 43, 113, 29) });
            top.Controls.Add(new Label { Text = "Noise reduction:", TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(0, 78, 113, 29) });
            ports.SetBounds(117, 43, 112, 29);
            ports.AccessibleName = "COM port";
            UpdatePortButton();
            UseDropdown(ports, menu =>
            {
                AddPortChoice(menu, "");
                string[] available = MixerSerial.Ports();
                foreach (string port in available) AddPortChoice(menu, port);
                if (mapping.Port.Length != 0 && !Array.Exists(available, port => MixerMapping.Same(port, mapping.Port)))
                    AddPortChoice(menu, mapping.Port);
            });
            connection.SetBounds(243, 43, Math.Max(90, top.Width - 243), 29);
            connection.TextAlign = ContentAlignment.MiddleLeft;
            connection.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var noise = OutlinedButton(NoiseLabels[mapping.Noise - 1]);
            noise.AccessibleName = "Noise reduction";
            noise.SetBounds(117, 78, 112, 29);
            UseDropdown(noise, menu =>
            {
                for (int i = 0; i < NoiseLabels.Length; i++)
                {
                    int level = i + 1;
                    AddChoice(menu, NoiseLabels[i], mapping.Noise == level, delegate
                    {
                        mapping.Noise = level;
                        noise.Text = NoiseLabels[level - 1];
                        changed();
                    });
                }
            });
            top.Controls.AddRange(new Control[] { ports, connection, noise });
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 49, Width = ClientSize.Width - Padding.Horizontal };
            var add = Palette.Button("Add slider");
            add.SetBounds(0, 10, 112, 36);
            add.Click += delegate
            {
                if (mapping.Sliders.Count == MixerMapping.Limit) return;
                mapping.Initialized = true;
                mapping.Sliders.Add(new List<string>());
                changed();
                BuildCards();
            };
            var close = Palette.Button("Close");
            close.SetBounds(bottom.Width - 96, 10, 96, 36);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            bottom.Controls.AddRange(new Control[] { add, close });
            var body = new Panel { Dock = DockStyle.Fill };
            cards.Controls.Add(stack);
            body.Controls.Add(cards);
            body.Controls.Add(vertical);
            Controls.Add(body);
            Controls.Add(bottom);
            Controls.Add(top);
            cards.Resize += delegate { ResizeViewport(); };
            Shown += delegate { FitCards(); };
            ResizeEnd += delegate { FitCards(); SaveWindowSize(saveSize); };
            vertical.ValueChanged += delegate { SizeVisibleCards(vertical.Value); stack.Top = -vertical.Value; };
            MouseWheel += ScrollWheel;
            monitor.Tick += delegate { UpdateStatus(); };
            edits.Tick += delegate { CommitEdit(); };
            motion.Tick += delegate { AnimateCards(); };
            FormClosing += delegate { CommitEdit(); SaveWindowSize(saveSize); };
            FormClosed += delegate { monitor.Dispose(); edits.Dispose(); motion.Dispose(); };
            BuildCards();
            UpdateStatus();
            monitor.Start();
        }

        private void SaveWindowSize(Action save)
        {
            Size current = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
            if (current.Width < MinimumSize.Width || current.Height < MinimumSize.Height || current == mapping.WindowSize) return;
            mapping.WindowSize = current;
            save();
        }

        private static Button OutlinedButton(string label)
        {
            var button = Palette.Button(label);
            button.FlatAppearance.MouseOverBackColor = Palette.Hover;
            button.Paint += delegate(object sender, PaintEventArgs e)
            {
                float width = button.ClientSize.Width - 1.5f, height = button.ClientSize.Height - 1.5f;
                if (width <= 10 || height <= 10) return;
                using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                using (var pen = new Pen(Color.FromArgb(77, 94, 120)))
                {
                    path.AddArc(.75f, .75f, 10, 10, 180, 90);
                    path.AddArc(width - 9.25f, .75f, 10, 10, 270, 90);
                    path.AddArc(width - 9.25f, height - 9.25f, 10, 10, 0, 90);
                    path.AddArc(.75f, height - 9.25f, 10, 10, 90, 90);
                    path.CloseFigure();
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    e.Graphics.DrawPath(pen, path);
                }
            };
            return button;
        }

        private bool ConfirmDelete(string title, string description)
        {
            using (var dialog = new Form { Text = title, BackColor = Palette.Background, ForeColor = Palette.Text,
                Font = Font, ClientSize = new Size(390, 154), StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Icon = Icon })
            {
                var detail = new Label { Text = description, Bounds = new Rectangle(18, 18, 354, 65), AutoEllipsis = true };
                var cancel = Palette.Button("Cancel");
                cancel.SetBounds(181, 96, 88, 36);
                cancel.DialogResult = DialogResult.Cancel;
                var delete = Palette.Button("Delete");
                delete.SetBounds(278, 96, 94, 36);
                delete.BackColor = Color.FromArgb(164, 44, 62);
                delete.FlatAppearance.MouseOverBackColor = Color.FromArgb(193, 55, 74);
                delete.DialogResult = DialogResult.OK;
                dialog.Controls.AddRange(new Control[] { detail, cancel, delete });
                dialog.CancelButton = cancel;
                dialog.AcceptButton = delete;
                dialog.ActiveControl = delete;
                return dialog.ShowDialog(this) == DialogResult.OK;
            }
        }

        private static void UseDropdown(Button button, Action<ContextMenuStrip> populate)
        {
            var menu = new ContextMenuStrip
            {
                Renderer = OutputMenuRenderer.Instance, BackColor = Palette.Card, ForeColor = Palette.Text,
                ShowImageMargin = false, ShowCheckMargin = false, Padding = new Padding(5)
            };
            button.Disposed += delegate { menu.Dispose(); };
            button.Paint += delegate(object sender, PaintEventArgs e)
            {
                int x = button.ClientSize.Width - 13, y = button.ClientSize.Height / 2;
                using (var brush = new SolidBrush(Palette.Muted))
                    e.Graphics.FillPolygon(brush, new[] { new Point(x - 3, y - 2), new Point(x + 3, y - 2), new Point(x, y + 2) });
            };
            menu.Opened += delegate { Palette.Round(menu, menu.Height, 7); };
            button.Click += delegate
            {
                while (menu.Items.Count > 0) menu.Items[0].Dispose();
                menu.Font = button.Font;
                try { populate(menu); }
                catch (Exception ex) { menu.Items.Add(ex.Message).Enabled = false; }
                menu.Show(button, new Point(0, button.Height), ToolStripDropDownDirection.BelowRight);
            };
        }

        private static void AddChoice(ContextMenuStrip menu, string text, bool selected, Action apply)
        {
            var item = new ToolStripMenuItem((selected ? "✓  " : "     ") + text)
            {
                Checked = selected, AccessibleName = text, Padding = new Padding(4, 3, 8, 3)
            };
            item.Click += delegate { apply(); };
            menu.Items.Add(item);
        }

        private void AddPortChoice(ContextMenuStrip menu, string port)
        {
            AddChoice(menu, port.Length == 0 ? "Auto detect" : port, MixerMapping.Same(mapping.Port, port), delegate
            {
                mapping.Port = port;
                serial.SelectPort(port);
                UpdatePortButton();
                UpdateStatus();
                changed();
            });
        }

        private void UpdatePortButton()
        {
            ports.Text = mapping.Port.Length == 0 ? "Auto detect" : mapping.Port;
        }

        private void UpdateStatus()
        {
            var frame = serial.Current;
            string label = frame == null
                ? "Looking for a controller. Close deej if it is using the port."
                : frame.Port + "  ·  " + frame.Baud + " baud  ·  " + frame.Values.Length + " inputs";
            if (connection.Text != label) connection.Text = label;
            if (rowCount != mapping.Sliders.Count && dragging == null) BuildCards();
            for (int i = 0; i < sliderCards.Count; i++)
            {
                string level = frame != null && i < frame.Values.Length
                    ? (frame.Values[i] * 100 / 1023) + "%" : "No signal";
                if (sliderCards[i].Level.Text != level) sliderCards[i].Level.Text = level;
            }
        }

        private readonly List<SliderCard> sliderCards = new List<SliderCard>();
        private readonly System.Windows.Forms.Timer edits = new System.Windows.Forms.Timer { Interval = 220 };
        private readonly System.Windows.Forms.Timer motion = new System.Windows.Forms.Timer { Interval = 16 };
        private SliderCard dragging;
        private int lastDragY, dragOffset, contentHeight;
        private bool reordered;

        private void QueueEdit()
        {
            edits.Stop();
            edits.Start();
        }

        private void CommitEdit()
        {
            if (!edits.Enabled) return;
            edits.Stop();
            changed();
        }

        private void MeasureSlots()
        {
            int top = 0;
            foreach (var card in sliderCards)
            {
                card.SlotTop = top;
                top += card.Height + 7;
            }
            contentHeight = sliderCards.Count == 0 ? 30 : top;
            stack.Height = Math.Max(contentHeight, cards.ClientSize.Height);
            int page = Math.Max(1, cards.ClientSize.Height);
            int maxScroll = Math.Max(0, contentHeight - page);
            vertical.LargeChange = page;
            vertical.SmallChange = 29;
            vertical.Maximum = Math.Max(0, contentHeight - 1);
            vertical.Value = Math.Min(vertical.Value, maxScroll);
            vertical.Visible = maxScroll > 0;
            stack.Top = -vertical.Value;
        }

        private void FitCards()
        {
            if (fitting) return;
            fitting = true;
            try
            {
                MeasureSlots();
                viewportHeight = cards.ClientSize.Height;
                if (dragging == null && !motion.Enabled) SnapCards();
                stack.Width = Math.Max(100, cards.ClientSize.Width - 7);
                SizeVisibleCards(vertical.Value);
            }
            finally { fitting = false; }
        }

        private void ResizeViewport()
        {
            if (fitting) return;
            if (viewportHeight != cards.ClientSize.Height)
            {
                FitCards();
                return;
            }
            int width = Math.Max(100, cards.ClientSize.Width - 7);
            if (stack.Width == width) return;
            stack.Width = width;
            SizeVisibleCards(vertical.Value);
        }

        private void SizeVisibleCards(int scroll)
        {
            int bottom = scroll + cards.ClientSize.Height;
            foreach (var card in sliderCards)
                if (card == dragging || card.Bottom >= scroll && card.Top <= bottom)
                    card.SetViewport(stack.Width, scroll - card.Top, bottom - card.Top);
        }

        private void SnapCards()
        {
            foreach (var card in sliderCards) card.Top = card.SlotTop;
        }

        private void BuildCards()
        {
            motion.Stop();
            stack.SuspendLayout();
            try
            {
                while (stack.Controls.Count > 0) stack.Controls[0].Dispose();
                sliderCards.Clear();
                rowCount = mapping.Sliders.Count;
                if (rowCount == 0)
                    stack.Controls.Add(new Label { Text = "Connect a controller or add a slider to set up a mapping.", AutoSize = true });
                foreach (var targets in mapping.Sliders)
                {
                    var row = new SliderCard(this, targets);
                    sliderCards.Add(row);
                    stack.Controls.Add(row);
                }
                SetSliderTitles();
                FitCards();
            }
            finally { stack.ResumeLayout(false); }
        }

        private void SetSliderTitles()
        {
            for (int i = 0; i < sliderCards.Count; i++)
            {
                sliderCards[i].Heading.Text = "Slider " + (i + 1);
                sliderCards[i].Grip.AccessibleName = "Drag to reorder slider " + (i + 1);
            }
        }

        private bool ScrollBy(int pixels)
        {
            int maxScroll = Math.Max(0, contentHeight - cards.ClientSize.Height);
            int position = Math.Max(0, Math.Min(maxScroll, vertical.Value + pixels));
            if (vertical.Value == position) return false;
            vertical.Value = position;
            return true;
        }

        private void ScrollWheel(object sender, MouseEventArgs e)
        {
            var handled = e as HandledMouseEventArgs;
            if (handled != null && handled.Handled) return;
            if (!cards.RectangleToScreen(cards.ClientRectangle).Contains(MousePosition)) return;
            if (ScrollBy(-e.Delta * 3 * 29 / 120) && handled != null) handled.Handled = true;
        }

        private void KeepVisible(Control input)
        {
            int top = stack.PointToClient(input.PointToScreen(Point.Empty)).Y;
            if (top < vertical.Value) ScrollBy(top - vertical.Value);
            int bottom = top + input.Height + 8;
            int visibleBottom = vertical.Value + cards.ClientSize.Height;
            if (bottom > visibleBottom) ScrollBy(bottom - visibleBottom);
        }

        private void BeginDrag(SliderCard row)
        {
            if (sliderCards.Count < 2 || dragging != null) return;
            dragging = row;
            reordered = false;
            lastDragY = MousePosition.Y;
            dragOffset = stack.PointToClient(MousePosition).Y - row.Top;
            row.BackColor = Palette.Hover;
            row.BringToFront();
            row.Grip.Capture = true;
            motion.Start();
        }

        private void DragMove(SliderCard row)
        {
            if (row != dragging || !row.Grip.Capture) return;
            int y = MousePosition.Y;
            int direction = Math.Sign(y - lastDragY);
            lastDragY = y;
            MoveDraggedCard(direction);
        }

        private void AnimateCards()
        {
            if (dragging != null)
            {
                int y = cards.PointToClient(MousePosition).Y;
                int direction = y < 28 ? -1 : y > cards.ClientSize.Height - 28 ? 1 : 0;
                if (direction != 0 && ScrollBy(direction * 10)) MoveDraggedCard(direction);
            }
            bool moving = false;
            foreach (var card in sliderCards)
            {
                if (card == dragging) continue;
                int distance = card.SlotTop - card.Top;
                if (distance == 0) continue;
                moving = true;
                card.Top += Math.Abs(distance) <= 2 ? distance : (int)Math.Ceiling(Math.Abs(distance) * .26) * Math.Sign(distance);
            }
            if (moving) SizeVisibleCards(vertical.Value);
            if (!moving && dragging == null) motion.Stop();
        }

        private void MoveDraggedCard(int direction)
        {
            if (dragging == null) return;
            var row = dragging;
            int pointer = stack.PointToClient(MousePosition).Y;
            row.Top = Math.Max(0, Math.Min(contentHeight - row.Height, pointer - dragOffset));
            int position = sliderCards.IndexOf(row);
            int destination = position;
            if (direction > 0)
            {
                while (destination + 1 < sliderCards.Count)
                {
                    var next = sliderCards[destination + 1];
                    if (pointer < next.SlotTop + Math.Min(next.Height / 2, 42)) break;
                    destination++;
                }
            }
            else if (direction < 0)
            {
                while (destination > 0)
                {
                    var previous = sliderCards[destination - 1];
                    if (pointer > previous.SlotTop + previous.Height - Math.Min(previous.Height / 2, 42)) break;
                    destination--;
                }
            }
            if (destination == position) return;
            sliderCards.RemoveAt(position);
            sliderCards.Insert(destination, row);
            reordered = true;
            SetSliderTitles();
            MeasureSlots();
        }

        private void EndDrag(SliderCard row)
        {
            if (row != dragging) return;
            dragging = null;
            row.Grip.Capture = false;
            row.BackColor = Palette.Card;
            motion.Start();
            if (!reordered) return;
            mapping.Sliders.Clear();
            foreach (var card in sliderCards) mapping.Sliders.Add(card.Targets);
            edits.Stop();
            changed();
        }


        private sealed class SliderCard : Panel
        {
            private readonly MixerDialog owner;
            public readonly List<string> Targets;
            public int SlotTop;
            public readonly Label Heading = Badge(Palette.Text, new Rectangle(39, 5, 82, 25));
            public readonly Label Level = Badge(Palette.Accent, new Rectangle(128, 5, 53, 25));
            public readonly Label Grip = new Label { Text = "≡", Cursor = Cursors.SizeAll,
                Bounds = new Rectangle(8, 4, 25, 27), TextAlign = ContentAlignment.MiddleCenter };
            private readonly Button remove = OutlinedButton("Remove slider");
            private readonly List<RoundedEdit> inputs = new List<RoundedEdit>();
            private readonly List<Button> deletes = new List<Button>();
            private readonly RoundedEdit newApp = new RoundedEdit("Add an app");
            private const string Placeholder = "Add an app, then press Enter";
            private int clipTop = Int32.MinValue, clipBottom = Int32.MaxValue;

            public SliderCard(MixerDialog owner, List<string> targets)
            {
                this.owner = owner;
                Targets = targets;
                Width = 600;
                BackColor = Palette.Card;
                Margin = new Padding(0, 0, 0, 7);
                SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
                Grip.MouseDown += delegate(object sender, MouseEventArgs e)
                {
                    if (e.Button == MouseButtons.Left) owner.BeginDrag(this);
                };
                Grip.MouseMove += delegate { owner.DragMove(this); };
                Grip.MouseUp += delegate { owner.EndDrag(this); };
                Grip.MouseCaptureChanged += delegate { if (!Grip.Capture) owner.EndDrag(this); };
                newApp.Edit.HandleCreated += delegate { SetCueBanner(newApp.Edit.Handle, 0x1501, new IntPtr(1), Placeholder); };
                newApp.Edit.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    string value = newApp.Edit.Text.Trim();
                    if (value.Length == 0 || Targets.Count == MixerMapping.Limit ||
                        Targets.Exists(target => MixerMapping.Same(target, value))) return;
                    Targets.Add(value);
                    AddInput(Targets.Count - 1);
                    Controls.SetChildIndex(newApp, Controls.Count - 1);
                    newApp.Edit.Clear();
                    LayoutFields();
                    owner.FitCards();
                    owner.KeepVisible(newApp);
                    owner.edits.Stop();
                    owner.changed();
                };
                remove.Click += delegate
                {
                    if (!owner.ConfirmDelete("Delete " + Heading.Text,
                        "Delete " + Heading.Text + " and its app assignments? The sliders below it will move up.")) return;
                    owner.mapping.Sliders.Remove(Targets);
                    owner.edits.Stop();
                    owner.changed();
                    owner.BuildCards();
                };
                Controls.AddRange(new Control[] { Grip, Heading, Level, remove, newApp });
                newApp.Edit.Enter += delegate { owner.KeepVisible(newApp); };
                for (int i = 0; i < Targets.Count; i++) AddInput(i);
                LayoutFields();
            }

            private static Label Badge(Color color, Rectangle bounds)
            {
                var result = new Label { TextAlign = ContentAlignment.MiddleCenter, ForeColor = color,
                    Bounds = bounds, BackColor = Palette.Background };
                result.Paint += delegate(object sender, PaintEventArgs e) { DrawFrame(e.Graphics, result.ClientRectangle, false); };
                Palette.Round(result, bounds.Height, 6);
                return result;
            }

            private void AddInput(int index)
            {
                var field = new RoundedEdit("App or device name");
                var input = field.Edit;
                input.Text = Targets[index];
                var delete = OutlinedButton("");
                delete.AccessibleName = "Remove app";
                delete.Paint += delegate(object sender, PaintEventArgs e)
                {
                    int x = delete.ClientSize.Width / 2, y = delete.ClientSize.Height / 2;
                    using (var pen = new Pen(Palette.Text))
                        e.Graphics.DrawLine(pen, x - 4, y, x + 4, y);
                };
                inputs.Add(field);
                deletes.Add(delete);
                Controls.Add(field);
                Controls.Add(delete);
                input.Enter += delegate { owner.KeepVisible(field); };
                input.TextChanged += delegate
                {
                    int currentIndex = inputs.IndexOf(field);
                    if (currentIndex < 0) return;
                    Targets[currentIndex] = input.Text.Trim();
                    owner.QueueEdit();
                };
                input.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    owner.CommitEdit();
                };
                delete.Click += delegate
                {
                    int currentIndex = inputs.IndexOf(field);
                    if (currentIndex < 0 || !owner.ConfirmDelete("Delete app",
                        "Remove “" + input.Text + "” from " + Heading.Text + "?")) return;
                    Targets.RemoveAt(currentIndex);
                    inputs.RemoveAt(currentIndex);
                    deletes.RemoveAt(currentIndex);
                    field.Dispose();
                    delete.Dispose();
                    LayoutFields();
                    owner.FitCards();
                    owner.edits.Stop();
                    owner.changed();
                };
            }

            private static void DrawFrame(Graphics graphics, Rectangle area, bool focus)
            {
                Palette.DrawRounded(graphics, area, 5, Color.Transparent, focus ? Palette.Accent : Palette.Border);
            }

            private sealed class RoundedEdit : Panel
            {
                public readonly TextBox Edit;
                public RoundedEdit(string label)
                {
                    BackColor = Palette.Card;
                    DoubleBuffered = true;
                    SetStyle(ControlStyles.ResizeRedraw, true);
                    Edit = new TextBox { BorderStyle = BorderStyle.None, BackColor = Palette.Background,
                        ForeColor = Palette.Text, MaxLength = 256, AccessibleName = label };
                    Controls.Add(Edit);
                    Edit.Enter += delegate { Invalidate(); };
                    Edit.Leave += delegate { Invalidate(); };
                    Click += delegate { Edit.Focus(); };
                }

                protected override void OnResize(EventArgs e)
                {
                    base.OnResize(e);
                    if (Edit == null) return;
                    Edit.SetBounds(9, Math.Max(0, (ClientSize.Height - Edit.PreferredHeight) / 2),
                        Math.Max(1, ClientSize.Width - 18), Edit.PreferredHeight);
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    base.OnPaint(e);
                    Palette.DrawRounded(e.Graphics, ClientRectangle, 5, Palette.Background, Edit.Focused ? Palette.Accent : Palette.Border);
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                e.Graphics.Clear(Palette.Background);
                Palette.DrawRounded(e.Graphics, ClientRectangle, 8, BackColor, Color.Transparent);
            }

            public void SetViewport(int width, int top, int bottom)
            {
                if (Width == width && clipTop == top && clipBottom == bottom) return;
                clipTop = top;
                clipBottom = bottom;
                if (Width != width) Width = width;
                LayoutFields(true);
            }

            private void LayoutFields(bool onlyVisible = false)
            {
                int width = ClientSize.Width;
                int height = 42 + 29 * (inputs.Count + 1);
                if (Height != height) Height = height;
                if (remove.Left != width - 117) remove.SetBounds(width - 117, 5, 105, 27);
                for (int i = 0; i < inputs.Count; i++)
                {
                    int y = 37 + i * 29;
                    if (onlyVisible && (y + 24 < clipTop || y > clipBottom)) continue;
                    var field = inputs[i];
                    if (field.Top != y || field.Width != width - 57)
                    {
                        field.SetBounds(12, y, width - 57, 24);
                        deletes[i].SetBounds(width - 39, y + 1, 27, 22);
                    }
                }
                int addY = 37 + inputs.Count * 29;
                if (!onlyVisible || (addY + 24 >= clipTop && addY <= clipBottom))
                    if (newApp.Top != addY || newApp.Width != width - 57)
                        newApp.SetBounds(12, addY, width - 57, 24);
            }

            [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
            private static extern IntPtr SetCueBanner(IntPtr hwnd, uint message, IntPtr wParam, string text);
        }

    }
}
