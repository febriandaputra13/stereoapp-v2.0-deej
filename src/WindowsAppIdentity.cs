using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace SoundStage
{
    internal sealed class WindowsAppIdentity
    {
        private const uint QueryLimitedInformation = 0x1000;
        private const int InsufficientBuffer = 122;
        private static readonly ConcurrentDictionary<string, ShellPresentation> ShellApps =
            new ConcurrentDictionary<string, ShellPresentation>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, string> ExecutableNames =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, ProcessDetails> processes = new Dictionary<int, ProcessDetails>();
        private Dictionary<int, int> parents;

        private sealed class ProcessDetails
        {
            public string Name, Path, ModelId;
        }

        private sealed class ShellPresentation
        {
            public string Name;
            public Bitmap Icon;
        }

        public void Resolve(Session session)
        {
            if (session.IsSystem)
            {
                session.DisplayName = "System sounds";
                session.ProcessName = "System sounds";
                return;
            }

            var process = ReadProcess(session.ProcessId);
            session.ProcessName = process.Name ?? "Unknown application";
            session.ExecutablePath = process.Path;
            string modelId = process.ModelId;
            int ownerId = session.ProcessId;
            var owner = process;

            // A WebView2 renderer or audio service may run without its host's
            // app identity. Walk to the real app and avoid grouping unrelated hosts.
            if (String.IsNullOrEmpty(modelId) && String.Equals(process.Name, "msedgewebview2", StringComparison.OrdinalIgnoreCase))
            {
                if (parents == null) parents = ReadParents();
                int child = session.ProcessId;
                for (int depth = 0; depth < 8; depth++)
                {
                    int parent;
                    if (!parents.TryGetValue(child, out parent) || parent <= 4 || parent == child) break;
                    var candidate = ReadProcess(parent);
                    if (String.IsNullOrEmpty(candidate.Name)) break;
                    if (!String.IsNullOrEmpty(candidate.ModelId) ||
                        !String.Equals(candidate.Name, process.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        ownerId = parent;
                        owner = candidate;
                        modelId = candidate.ModelId;
                        break;
                    }
                    child = parent;
                }
            }

            session.OwnerProcessId = ownerId;
            session.OwnerProcessName = owner.Name ?? session.ProcessName;
            session.PresentationPath = owner.Path ?? process.Path;
            session.AppModelId = modelId;
            var presentation = GetShellPresentation(modelId);
            if (presentation != null && !String.IsNullOrWhiteSpace(presentation.Name))
                session.DisplayName = presentation.Name;
            else if (!String.IsNullOrEmpty(session.PresentationPath))
                session.DisplayName = ExecutableNames.GetOrAdd(session.PresentationPath, ReadExecutableName);
            if (String.IsNullOrWhiteSpace(session.DisplayName)) session.DisplayName = session.OwnerProcessName;
        }

        public static Image CopyAppIcon(Session session)
        {
            var app = GetShellPresentation(session.AppModelId);
            if (app != null && app.Icon != null) return (Image)app.Icon.Clone();
            string path = session.PresentationPath ?? session.ExecutablePath;
            if (String.IsNullOrEmpty(path)) return null;
            try
            {
                using (var icon = Icon.ExtractAssociatedIcon(path))
                    return icon == null ? null : icon.ToBitmap();
            }
            catch (System.IO.IOException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private static string ReadExecutableName(string path)
        {
            try
            {
                var version = FileVersionInfo.GetVersionInfo(path);
                string description = version.FileDescription;
                if (!String.IsNullOrWhiteSpace(description)) return description.Trim();
                return String.IsNullOrWhiteSpace(version.ProductName) ? "" : version.ProductName.Trim();
            }
            catch { return ""; }
        }

        private ProcessDetails ReadProcess(int pid)
        {
            ProcessDetails details;
            if (processes.TryGetValue(pid, out details)) return details;
            details = new ProcessDetails();
            processes[pid] = details;
            try { using (var process = Process.GetProcessById(pid)) details.Name = process.ProcessName; }
            catch (ArgumentException) { return details; }
            catch (InvalidOperationException) { return details; }
            IntPtr handle = OpenProcess(QueryLimitedInformation, false, (uint)pid);
            if (handle == IntPtr.Zero) return details;
            try
            {
                var path = new StringBuilder(32768);
                int length = path.Capacity;
                if (QueryFullProcessImageName(handle, 0, path, ref length)) details.Path = path.ToString();
                uint count = 0;
                if (GetApplicationUserModelId(handle, ref count, null) == InsufficientBuffer && count > 0 && count <= 512)
                {
                    var model = new StringBuilder((int)count);
                    if (GetApplicationUserModelId(handle, ref count, model) == 0 && model.Length > 0)
                        details.ModelId = model.ToString();
                }
            }
            finally { CloseHandle(handle); }
            return details;
        }

        private static Dictionary<int, int> ReadParents()
        {
            var result = new Dictionary<int, int>();
            IntPtr snapshot = CreateToolhelp32Snapshot(2, 0);
            if (snapshot == new IntPtr(-1)) return result;
            try
            {
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                if (Process32First(snapshot, ref entry))
                    do { result[(int)entry.ProcessId] = (int)entry.ParentId; }
                    while (Process32Next(snapshot, ref entry));
            }
            finally { CloseHandle(snapshot); }
            return result;
        }

        private static ShellPresentation GetShellPresentation(string modelId)
        {
            if (String.IsNullOrEmpty(modelId) || modelId.IndexOf('!') < 0) return null;
            return ShellApps.GetOrAdd(modelId, ReadShellPresentation);
        }

        private static ShellPresentation ReadShellPresentation(string modelId)
        {
            var result = new ShellPresentation();
            IShellAppItem item = null;
            IntPtr displayName = IntPtr.Zero, icon = IntPtr.Zero;
            try
            {
                Guid iid = typeof(IShellAppItem).GUID;
                if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + modelId, IntPtr.Zero, ref iid, out item) < 0 || item == null)
                    return result;
                if (item.GetDisplayName(0, out displayName) == 0)
                    result.Name = Marshal.PtrToStringUni(displayName);
                var imageFactory = item as IShellAppImage;
                if (imageFactory != null && imageFactory.GetImage(new NativeSize { Width = 32, Height = 32 }, 4, out icon) == 0 && icon != IntPtr.Zero)
                    result.Icon = Image.FromHbitmap(icon);
            }
            catch (COMException) { }
            catch (ArgumentException) { }
            finally
            {
                if (icon != IntPtr.Zero) DeleteObject(icon);
                if (displayName != IntPtr.Zero) Marshal.FreeCoTaskMem(displayName);
                if (item != null) Marshal.ReleaseComObject(item);
            }
            return result;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ProcessEntry
        {
            public uint Size, Usage, ProcessId;
            public UIntPtr Heap;
            public uint ModuleId, Threads, ParentId;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Executable;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize { public int Width, Height; }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellAppItem
        {
            [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);
            [PreserveSig] int GetParent(out IntPtr parent);
            [PreserveSig] int GetDisplayName(uint type, out IntPtr name);
        }

        [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellAppImage
        {
            [PreserveSig] int GetImage(NativeSize size, uint flags, out IntPtr bitmap);
        }

        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr handle, uint flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder id);
        [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
        [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
        private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
        private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellAppItem item);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    }
}
