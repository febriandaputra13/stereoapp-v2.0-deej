using System;
using System.IO;
using System.Media;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SoundStage
{
    // Exercises real Core Audio using only this process's silent stereo session.
    // Does not change the user's default device or another application's levels.
    internal static class AudioRegression
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                using (var wave = new MemoryStream())
                {
                    var w = new BinaryWriter(wave);
                    int bytes = 44100 * 2 * 2;
                    w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
                    w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
                    w.Write((short)1); w.Write((short)2); w.Write(44100); w.Write(176400);
                    w.Write((short)4); w.Write((short)16);
                    w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(bytes); w.Write(new byte[bytes]);
                    wave.Position = 0;
                    using (var player = new SoundPlayer(wave))
                    {
                        player.PlayLooping();
                        try { if (args.Length > 0 && args[0] == "--ui") Watch(); else Run(); }
                        finally { player.Stop(); }
                    }
                }
                Console.WriteLine(args.Length > 0 && args[0] == "--ui" ? "UI fixture stopped." : "PASS: real Windows session volume, mute, pan, refresh lifetime and UI controls.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
        }

        static T Field<T>(object obj, string name)
        { return (T)obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj); }

        static void Watch()
        {
            Session s = Find();
            var volume = Field<ISimpleAudioVolume>(s, "simple");
            var channels = Field<IChannelAudioVolume>(s, "channels");
            string previous = null;
            for (int i = 0; i < 120; i++)
            {
                float v, l, r;
                Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out v));
                Marshal.ThrowExceptionForHR(channels.GetChannelVolume(0, out l));
                Marshal.ThrowExceptionForHR(channels.GetChannelVolume(1, out r));
                string current = "UI fixture: volume=" + v + " left=" + l + " right=" + r;
                if (current != previous) { Console.WriteLine(current); previous = current; }
                Thread.Sleep(1000);
            }
        }

        static Session Find()
        {
            for (int i = 0; i < 20; i++)
            {
                foreach (Session s in Audio.GetSessions())
                    if (s.ProcessId == Process.GetCurrentProcess().Id) return s;
                Thread.Sleep(100);
            }
            throw new Exception("Silent test session was not enumerated.");
        }
        static void Near(float actual, float expected, string label)
        {
            if (Math.Abs(actual - expected) > .001f) throw new Exception(label + ": expected " + expected + ", read " + actual);
            Console.WriteLine("PASS: " + label + " = " + actual);
        }
        static void Run()
        {
            CheckHardwareMixer();
            Session s = Find();
            var volume = Field<ISimpleAudioVolume>(s, "simple");
            var channels = Field<IChannelAudioVolume>(s, "channels");
            float original; bool muted;
            Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out original));
            Marshal.ThrowExceptionForHR(volume.GetMute(out muted));
            uint count; Marshal.ThrowExceptionForHR(channels.GetChannelCount(out count));
            if (count != 2) throw new Exception("Test requires a stereo session; got " + count);
            var levels = new float[count]; Marshal.ThrowExceptionForHR(channels.GetAllVolumes(count, levels));
            try
            {
                float actual; bool mute;
                foreach (float v in new float[] { .37f, 0f, 1f })
                { s.SetVolume(v); Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out actual)); Near(actual, v, "Volume"); }
                s.SetMute(true); Marshal.ThrowExceptionForHR(volume.GetMute(out mute));
                if (!mute) throw new Exception("Mute did not take effect.");
                s.SetMute(false); Marshal.ThrowExceptionForHR(volume.GetMute(out mute));
                if (mute) throw new Exception("Unmute did not take effect.");
                Console.WriteLine("PASS: mute and unmute");
                foreach (float p in new float[] { -1f, 0f, 1f, -.5f })
                {
                    s.SetPan(p);
                    Marshal.ThrowExceptionForHR(channels.GetChannelVolume(0, out actual)); Near(actual, p > 0 ? 1-p : 1, "Left at pan " + p);
                    Marshal.ThrowExceptionForHR(channels.GetChannelVolume(1, out actual)); Near(actual, p < 0 ? 1+p : 1, "Right at pan " + p);
                }
                // Repeated enumeration and collection must not disconnect existing controls.
                for (int i = 0; i < 6; i++) { Find(); GC.Collect(); GC.WaitForPendingFinalizers(); }
                s.SetVolume(.62f); Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out actual)); Near(actual, .62f, "After refresh + GC");
                using (var card = new SessionCard(s, 0, (key, p) => s.SetPan(p), (key, v) => s.SetVolume(v), (key, m) => s.SetMute(m)))
                {
                    var slider = Field<TrackBar>(card, "volume"); slider.Value = 23;
                    typeof(TrackBar).GetMethod("OnScroll", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(slider, new object[] { EventArgs.Empty });
                    Marshal.ThrowExceptionForHR(volume.GetMasterVolume(out actual)); Near(actual, .23f, "UI volume event");
                    slider = Field<TrackBar>(card, "pan"); slider.Value = -100;
                    typeof(TrackBar).GetMethod("OnScroll", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(slider, new object[] { EventArgs.Empty });
                    Marshal.ThrowExceptionForHR(channels.GetChannelVolume(1, out actual)); Near(actual, 0, "UI pan event");
                    slider.Value = 3;
                    typeof(TrackBar).GetMethod("OnScroll", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(slider, new object[] { EventArgs.Empty });
                    if (slider.Value != 0) throw new Exception("Center magnet failed.");
                    Marshal.ThrowExceptionForHR(channels.GetChannelVolume(1, out actual)); Near(actual, 1, "UI magnetic center");
                }
            }
            finally
            {
                Guid context = Guid.Empty;
                Marshal.ThrowExceptionForHR(volume.SetMasterVolume(original, ref context));
                Marshal.ThrowExceptionForHR(volume.SetMute(muted, ref context));
                Marshal.ThrowExceptionForHR(channels.SetAllVolumes(count, levels, ref context));
            }
        }

        static void CheckHardwareMixer()
        {
            int[] values = MixerSerial.ParseFrame("512|1023|0|1|2|3|4|5\r");
            if (values == null || values.Length != 8 || values[0] != 512 || values[1] != 1023)
                throw new Exception("Eight-channel deej frame did not parse.");
            foreach (var invalid in new[] { "", "512||0", "1024|0", "-1|0", "deej|4" })
                if (MixerSerial.ParseFrame(invalid) != null) throw new Exception("Accepted invalid frame: " + invalid);

            var mapping = new MixerMapping { Port = "COM3", Initialized = true, Noise = 1,
                WindowSize = new System.Drawing.Size(715, 520) };
            mapping.Sliders.Add(new System.Collections.Generic.List<string> { "ms-teams.exe", "Zoom.exe" });
            mapping.Sliders.Add(new System.Collections.Generic.List<string> { "master" });
            var changes = new HardwareSliderValues();
            var first = changes.Read(new MixerFrame("COM3", 9600, 1, values), mapping);
            if (first.Count != 2) throw new Exception("Expected mapped sliders to apply on connect.");
            Near(first[0].Value, .5f, "Hardware slider midpoint");
            Near(first[1].Value, 1f, "Hardware slider maximum");
            if (changes.Read(new MixerFrame("COM3", 9600, 1, new[] { 515, 1023, 0, 1, 2, 3, 4, 5 }), mapping).Count != 0)
                throw new Exception("Hardware slider jitter was not filtered.");
            mapping.Sliders.Reverse();
            changes.Reapply();
            var next = changes.Read(new MixerFrame("COM3", 9600, 1, values), mapping);
            Near(next[1].Value, 1f, "Reordered hardware slider");

            string folder = Path.Combine(Path.GetTempPath(), "StereoApp-mixer-test-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(folder, "mixer.xml");
            try
            {
                mapping.Save(path);
                var loaded = MixerMapping.Load(path);
                if (loaded.Port != "COM3" || loaded.WindowSize != mapping.WindowSize || loaded.Sliders.Count != 2 ||
                    loaded.Sliders[0][0] != "master" || loaded.Sliders[1].Count != 2)
                    throw new Exception("Mixer settings did not preserve slider order and assignments.");
                mapping.Port = "";
                mapping.Save(path);
                if (MixerMapping.Load(path).Port != "") throw new Exception("Mixer settings did not replace an older save.");
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".tmp");
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
            Console.WriteLine("PASS: deej frames, noise filtering, remapping and local settings");
        }
    }
}
