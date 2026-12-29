using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.Cryptography;
using System.IO;
using System.Threading;
using System.IO.MemoryMappedFiles;

namespace AwayGuard
{
    internal static class Platform
    {
        internal static readonly int Session = Process.GetCurrentProcess().SessionId;
        internal static readonly int Pid = Process.GetCurrentProcess().Id;
        internal static readonly string UserId = WindowsIdentity.GetCurrent().User.Value;
        internal static string DataRoot
        {
            get
            {
                string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if(String.IsNullOrWhiteSpace(local) || !Path.IsPathRooted(local))
                    throw new IOException("无法定位当前账户的本地应用数据目录。");
                return Path.Combine(local,"AwayGuard-Windows");
            }
        }
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool LockWorkStation();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int len);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr level);
        [DllImport("kernel32.dll")] internal static extern uint SetThreadExecutionState(uint flags);
        [DllImport("wtsapi32.dll")] internal static extern bool WTSRegisterSessionNotification(IntPtr handle, int flags);
        [DllImport("wtsapi32.dll")] internal static extern bool WTSUnRegisterSessionNotification(IntPtr handle);
        [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(IntPtr server, int id, int type, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr ptr);

        // The build targets x64. WTSINFOEXW.Data starts at offset 8 due to LARGE_INTEGER alignment.
        internal static bool? Locked()
        {
            IntPtr data;
            int size;
            if (!WTSQuerySessionInformationW(IntPtr.Zero, Session, 25, out data, out size)) return null;
            try
            {
                if (size < 20 || Marshal.ReadInt32(data, 0) != 1 || Marshal.ReadInt32(data, 8) != Session)
                    return null;
                int flags = Marshal.ReadInt32(data, 16);
                if (flags == 0) return true;
                if (flags == 1) return false;
                return null;
            }
            finally { WTSFreeMemory(data); }
        }

        internal static bool HasFocus()
        {
            int id;
            IntPtr window=GetForegroundWindow();
            return window!=IntPtr.Zero && GetWindowThreadProcessId(window,out id)!=0 && id==Pid;
        }

        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder name,ref int length);
        // The authentication broker may own the foreground on the interactive desktop,
        // or switch to the secure desktop (no foreground HWND). Never read a credential caption.
        internal static bool VerificationForeground()
        {
            int id;
            IntPtr window=GetForegroundWindow();
            if(window==IntPtr.Zero) return true;
            if(GetWindowThreadProcessId(window,out id)==0) return false;
            if(id==Pid) return true;
            IntPtr process=OpenProcess(0x1000,false,id);
            if(process==IntPtr.Zero) return false;
            try
            {
                int capacity=1024;
                var path=new StringBuilder(capacity);
                if(!QueryFullProcessImageName(process,0,path,ref capacity)) return false;
                string executable=path.ToString();
                string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                return String.Equals(executable,Path.Combine(win,@"System32\CredentialUIBroker.exe"),StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(executable,Path.Combine(win,@"System32\LogonUI.exe"),StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(executable,Path.Combine(win,@"SystemApps\Microsoft.CredDialogHost_cw5n1h2txyewy\CredDialogHost.exe"),StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseHandle(process); }
        }

        // Only called during the incident. Read the caption only with the separate opt-in.
        internal static string OtherWindow(bool titles)
        {
            IntPtr active = GetForegroundWindow();
            int id;
            if (active == IntPtr.Zero || GetWindowThreadProcessId(active, out id) == 0 || id == Pid) return null;
            string name;
            try { using (var app = Process.GetProcessById(id)) name = app.ProcessName; }
            catch { name = "无法识别的应用"; }
            if (!titles) return name;
            var text = new StringBuilder(121);
            int verify;
            if (GetWindowText(active, text, text.Capacity) > 0 &&
                GetWindowThreadProcessId(active, out verify) != 0 && verify == id)
                return name + "  ·  " + text.ToString().Replace('\n', ' ').Replace('\r', ' ');
            return name;
        }
    }

    internal sealed class Options
    {
        internal bool Bright = true, CameraOn, Titles, LockOnce;
        private readonly string path;
        internal Options(string root) { path = Path.Combine(root, "preferences.dat"); }
        internal void Load()
        {
            if (!File.Exists(path)) return;
            var data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            if ((data.Length != 4 && data.Length != 5) || data[0] != 1) throw new InvalidDataException();
            Bright = data[1] == 1;
            CameraOn = data[2] == 1;
            Titles = data[3] == 1;
            LockOnce = data.Length>4 && data[4]==1;
        }
        internal void Save()
        {
            var data = new byte[] {1, (byte)(Bright ? 1:0), (byte)(CameraOn ? 1:0), (byte)(Titles ? 1:0), (byte)(LockOnce ? 1:0)};
            File.WriteAllBytes(path, ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
        }
    }

    // Local, per-session commands carry no user content. There is deliberately no "disarm" command.
    internal sealed class Signals : IDisposable
    {
        #if GUARD_TEST
        private static readonly string Id = @"Local\AwayGuard.Windows.Tests." + Platform.Pid;
#else
        private static readonly string Id = @"Local\AwayGuard.Windows.Public.1." + Platform.UserId;
#endif
        private readonly Mutex mutex;
        private readonly EventWaitHandle away, back, show;
        private readonly MemoryMappedFile map;
        private readonly MemoryMappedViewAccessor status;
        internal readonly bool First;
        internal Signals()
        {
            mutex = new Mutex(false, Id, out First);
            if (!First) return;
            away = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".away");
            back = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".back");
            show = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".show");
            map = MemoryMappedFile.CreateNew(Id + ".state", 4);
            status = map.CreateViewAccessor(0, 4);
            status.Write(0, 2);
        }
        internal void Publish(Phase phase) { status.Write(0, (int)phase); }
        internal static int GetState()
        {
            try
            {
                using (var file = MemoryMappedFile.OpenExisting(Id + ".state", MemoryMappedFileRights.Read))
                using (var view = file.CreateViewAccessor(0, 4, MemoryMappedFileAccess.Read))
                    return view.ReadInt32(0);
            }
            catch (FileNotFoundException) { return 1; }
        }
        internal static int Send(string command)
        {
            string name = Id + (command == "/return" ? ".back" : command == "/away" ? ".away" : ".show");
            for (int i=0; i<10; i++)
            {
                EventWaitHandle signal;
                if (EventWaitHandle.TryOpenExisting(name, out signal))
                {
                    using (signal) return signal.Set() ? 0 : 2;
                }
                Thread.Sleep(50);
            }
            return 1;
        }
        internal bool Away { get { return away.WaitOne(0); } }
        internal bool Return { get { return back.WaitOne(0); } }
        internal bool Show { get { return show.WaitOne(0); } }
        public void Dispose()
        {
            if (First) { status.Dispose(); map.Dispose(); show.Dispose(); back.Dispose(); away.Dispose(); }
            mutex.Dispose();
        }
    }
}
