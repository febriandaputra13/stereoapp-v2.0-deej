using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace SoundStage
{
    internal sealed class HardwareVolume : IDisposable
    {
        private readonly MixerSerial serial;
        private readonly Thread worker;
        private readonly HardwareSliderValues values = new HardwareSliderValues();
        private readonly object writeLock = new object();
        private readonly Dictionary<string, List<VolumeWrite>> writes = new Dictionary<string, List<VolumeWrite>>();
        private readonly Dictionary<string, List<Session>> targets = new Dictionary<string, List<Session>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> renderDevices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> captureDevices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private volatile MixerMapping config;
        private volatile bool stopping;
        private readonly List<VolumeWrite> masterWrites = new List<VolumeWrite>();
        private string defaultRender, defaultCapture;
        private DateTime refreshAfter;
        private List<Session> sessions = new List<Session>();

        private struct VolumeWrite
        {
            public float Level;
            public DateTime At;
            public bool Matches(float level)
            {
                return (DateTime.UtcNow - At).TotalSeconds < 2 && Math.Abs(level - Level) < .006f;
            }
        }

        public HardwareVolume(MixerSerial serial, MixerMapping mapping)
        {
            this.serial = serial;
            Configure(mapping);
            worker = new Thread(Run) { IsBackground = true, Name = "StereoApp hardware volume" };
            worker.Start();
        }

        public void Configure(MixerMapping mapping)
        {
            var copy = new MixerMapping { Port = mapping.Port, Noise = mapping.Noise };
            foreach (var row in mapping.Sliders)
                copy.Sliders.Add(row.FindAll(target => !String.IsNullOrWhiteSpace(target)));
            config = copy;
        }

        public bool IsOwnVolume(string key, float volume)
        {
            lock (writeLock)
            {
                List<VolumeWrite> recent;
                return writes.TryGetValue(key, out recent) && recent.Exists(write => write.Matches(volume));
            }
        }

        public bool IsOwnMasterChange(string before, string after)
        {
            string[] old = before.Split('|'), next = after.Split('|');
            if (old.Length != next.Length || old.Length <= 3) return false;
            for (int i = 0; i < old.Length; i++)
                if (i != 3 && old[i] != next[i]) return false;
            string[] oldLevel = old[3].Split(':'), newLevel = next[3].Split(':');
            float value;
            if (oldLevel.Length != 2 || newLevel.Length != 2 || oldLevel[1] != newLevel[1] ||
                !Single.TryParse(newLevel[0], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            lock (writeLock) return masterWrites.Exists(write => write.Matches(value));
        }

        private void Run()
        {
            MixerMapping last = null;
            MixerFrame consumed = null;
            int generation = -1;
            while (!stopping)
            {
                try
                {
                    var frame = serial.Current;
                    var mapping = config;
                    if (frame == null || mapping.Sliders.Count == 0 ||
                        (mapping.Port.Length > 0 && !MixerMapping.Same(frame.Port, mapping.Port)))
                    {
                        consumed = null;
                        Thread.Sleep(12);
                        continue;
                    }
                    if (mapping != last)
                    {
                        values.Remap(last, mapping);
                        last = mapping;
                        consumed = null;
                    }
                    if (frame != consumed)
                    {
                        if (frame.Connection != generation || DateTime.UtcNow >= refreshAfter)
                        {
                            Refresh();
                            generation = frame.Connection;
                            frame = serial.Current;
                            if (frame == null || frame.Connection != generation || config != mapping) continue;
                        }
                        consumed = frame;
                        var moves = values.Read(frame, mapping);
                        if (moves.Count > 0) Apply(mapping, moves);
                    }
                }
                catch (Exception ex)
                {
                    Audio.Log("Hardware volume worker", ex);
                    Thread.Sleep(250);
                }
                Thread.Sleep(8);
            }
        }

        private void Refresh()
        {
            var outputs = Audio.GetDevices();
            sessions = Audio.GetSessions(outputs);
            targets.Clear();
            foreach (var session in sessions)
            {
                AddTarget(session.IsSystem ? "system" : Normalize(session.ProcessName), session);
                if (!session.IsSystem)
                {
                    AddTarget(Normalize(session.DisplayName), session);
                    AddTarget(Normalize(session.OwnerProcessName), session);
                }
            }
            defaultRender = ReadDevices(outputs, renderDevices);
            defaultCapture = ReadDevices(Audio.GetDevices(EDataFlow.Capture), captureDevices);
            refreshAfter = DateTime.UtcNow.AddSeconds(3);
            lock (writeLock)
            {
                foreach (string key in new List<string>(writes.Keys))
                    if ((DateTime.UtcNow - writes[key][writes[key].Count - 1].At).TotalSeconds >= 2) writes.Remove(key);
            }
        }

        private void AddTarget(string name, Session session)
        {
            if (name.Length == 0) return;
            List<Session> matches;
            if (!targets.TryGetValue(name, out matches)) targets[name] = matches = new List<Session>();
            if (!matches.Contains(session)) matches.Add(session);
        }

        private static string ReadDevices(List<AudioDevice> devices, Dictionary<string, string> lookup)
        {
            lookup.Clear();
            string defaultDevice = null;
            foreach (var device in devices)
            {
                lookup[device.Name] = device.Id;
                if (device.IsDefault) defaultDevice = device.Id;
            }
            return defaultDevice;
        }

        private void Apply(MixerMapping mapping, List<KeyValuePair<int, float>> moves)
        {
            var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in mapping.Sliders)
                foreach (string target in row) assigned.Add(Normalize(target));
            foreach (var move in moves)
            {
                if (stopping || config != mapping) return;
                var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string target in mapping.Sliders[move.Key])
                {
                    var normalized = Normalize(target);
                    if (normalized == "master" || normalized == "mic")
                    {
                        SetEndpoint(normalized == "master" ? defaultRender : defaultCapture, move.Value);
                        continue;
                    }
                    IEnumerable<Session> matches;
                    List<Session> named;
                    if (normalized == "deej.current")
                    {
                        var foreground = ForegroundProcesses();
                        matches = sessions.FindAll(s => !s.IsSystem && (foreground.Contains((uint)s.ProcessId) ||
                            foreground.Contains((uint)s.OwnerProcessId)));
                    }
                    else if (normalized == "deej.unmapped")
                        matches = sessions.FindAll(s => !s.IsSystem && !assigned.Contains(Normalize(s.ProcessName)) &&
                            !assigned.Contains(Normalize(s.DisplayName)) && !assigned.Contains(Normalize(s.OwnerProcessName)));
                    else if (targets.TryGetValue(normalized, out named)) matches = named;
                    else
                    {
                        string endpoint;
                        if (renderDevices.TryGetValue(target, out endpoint)) SetEndpoint(endpoint, move.Value);
                        if (captureDevices.TryGetValue(target, out endpoint)) SetEndpoint(endpoint, move.Value);
                        continue;
                    }
                    foreach (var session in matches)
                    {
                        if (!changed.Add(session.Key)) continue;
                        lock (writeLock)
                        {
                            List<VolumeWrite> recent;
                            if (!writes.TryGetValue(session.Key, out recent)) writes[session.Key] = recent = new List<VolumeWrite>();
                            Record(recent, move.Value);
                        }
                        try { session.SetVolume(move.Value); }
                        catch (COMException) { refreshAfter = DateTime.UtcNow; }
                    }
                }
            }
        }

        private void SetEndpoint(string id, float value)
        {
            if (String.IsNullOrEmpty(id)) return;
            if (MixerMapping.Same(id, defaultRender))
                lock (writeLock) Record(masterWrites, value);
            try { Audio.SetMixerEndpointVolume(id, value); }
            catch (COMException) { refreshAfter = DateTime.UtcNow; }
        }

        private static void Record(List<VolumeWrite> writes, float value)
        {
            if (writes.Count == 12) writes.RemoveAt(0);
            writes.Add(new VolumeWrite { Level = value, At = DateTime.UtcNow });
        }

        private static string Normalize(string value)
        {
            string name = (value ?? "").Trim().ToLowerInvariant();
            return name.EndsWith(".exe", StringComparison.Ordinal) ? name.Substring(0, name.Length - 4) : name;
        }

        private static HashSet<uint> ForegroundProcesses()
        {
            var ids = new HashSet<uint>();
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero) return ids;
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            if (pid != 0) ids.Add(pid);
            EnumChildWindows(window, delegate(IntPtr child, IntPtr unused)
            {
                uint childId;
                GetWindowThreadProcessId(child, out childId);
                if (childId != 0) ids.Add(childId);
                return true;
            }, IntPtr.Zero);
            return ids;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        private delegate bool ChildWindowCallback(IntPtr hwnd, IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr hwnd, ChildWindowCallback callback, IntPtr state);

        public void Dispose()
        {
            stopping = true;
            worker.Join(700);
        }
    }
}
