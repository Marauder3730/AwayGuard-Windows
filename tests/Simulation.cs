// Compile only with Guard.cs, Flow.cs and Archive.cs, /main:AwayGuard.Simulation.
// Intentionally DO NOT reference System.Windows.Forms or any platform implementation.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace System.Windows.Forms
{
    internal enum FormWindowState { Normal, Minimized }
    internal enum UnhandledExceptionMode { CatchException }
    internal enum MessageBoxButtons { OK }
    internal enum MessageBoxIcon { Warning }
    internal class ApplicationContext : IDisposable
    {
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { }
        public void ExitThread() { }
    }
    internal static class Application
    {
        public static event ThreadExceptionEventHandler ThreadException { add {} remove {} }
        public static void EnableVisualStyles() { }
        public static void SetCompatibleTextRenderingDefault(bool on) { }
        public static void SetUnhandledExceptionMode(UnhandledExceptionMode mode) { }
        public static void Run(ApplicationContext context) { throw new InvalidOperationException(); }
    }
    internal static class MessageBox
    {
        public static void Show(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        { throw new InvalidOperationException(text); }
    }
    internal class Screen
    {
        public static Screen PrimaryScreen = new Screen();
        public static Screen[] AllScreens = { PrimaryScreen, new Screen { Bounds = new Rectangle(-800,0,800,600) } };
        public Rectangle Bounds = new Rectangle(0,0,1920,1080);
        public Rectangle WorkingArea { get { return Bounds; } }
    }
    internal class Timer
    {
        public int Interval;
        public event EventHandler Tick { add {} remove {} }
        public void Start() { }
        public void Dispose() { }
    }
}

namespace AwayGuard
{
    internal class Stopwatch
    {
        public static long Ms;
        public static Stopwatch StartNew() { return new Stopwatch(); }
        public long ElapsedMilliseconds { get { return Ms; } }
    }

    internal static class Platform
    {
        public static string DataRoot;
        public static int Session = 12, Locks;
        public static uint Power;
        public static bool IsLocked, Focus = true;
        public static uint GetDpiForSystem() { return 96; }
        public static bool HasFocus() { return Focus; }
        public static bool BrokerFocus=true;
        public static bool VerificationForeground() { return Focus || BrokerFocus; }
        public static bool LockWorkStation() { Interlocked.Increment(ref Locks); return true; }
        public static void SetProcessDpiAwarenessContext(IntPtr context) { }
        public static void SetForegroundWindow(IntPtr hwnd) { }
        public static uint SetThreadExecutionState(uint flags) { return Power=flags; }
        public static bool? Locked() { return IsLocked; }
        public static string OtherWindow(bool titles) { return titles ? "Mock title" : "MockApp"; }
    }
    internal sealed class Signals : IDisposable
    {
        public bool First = true, Away, Return, Show = false;
        public Phase State;
        public static int GetState() { return 0; }
        public static int Send(string command) { return 0; }
        public void Publish(Phase state) { State=state; }
        public void Dispose() { }
    }
    internal sealed class Options
    {
        public static bool ForceLock;
        public bool CameraOn, Titles = false, Bright = true, LockOnce=ForceLock;
        public Options(string root) { CameraOn=Camera.Mode!=0; }
        public void Load() { }
    }
    internal sealed class Home
    {
        public static Home Current;
        public Home(Options o,float factor) { Current=this; }
        public Action OnAway, OnHistory, OnReturn, OnDisplay, OnSession;
        public Action OnPhotoHistory = null;
        public Func<bool> Guarding;
        public event Action FormClosed { add {} remove {} }
        public string Note;
        public bool Enabled = true, Registered = true, IsDisposed;
        public IntPtr Handle = IntPtr.Zero;
        public FormWindowState WindowState;
        public void Show() { }
        public void Hide() { }
        public void Invalidate() { }
        public void Activate() { }
        public void BeginInvoke(Action action) { action(); }
        public void Dispose() { IsDisposed=true; }
    }
    internal sealed class ShieldWindow
    {
        public static int Count;
        public static ShieldWindow Last;
        private static int next;
        public Action<ShieldWindow> OnOwner;
        public Action OnActivity, OnClose;
        public string Hint = "";
        public void Invalidate() { }
        public void ClickOwner() { OnOwner(this); }
        public Rectangle Bounds;
        public bool Visible;
        public FormWindowState WindowState = FormWindowState.Normal;
        public IntPtr Handle = IntPtr.Zero;
        public ShieldWindow(Rectangle rect, bool camera, bool titles, Action close,bool lockOnce)
        {
            Bounds=rect; OnClose=close; Last=this; Handle=(IntPtr)(++next);
        }
        public void Present() { Count++; Visible=true; }
        public void Remove() { Count--; Visible=false; }
        public void UpdateState(Phase phase,int sec) { }
        public void Update() { }
        public void Refresh() { }
        public void Activate() { }
    }
    internal sealed class Report : IDisposable
    {
        public static string Selected;
        private readonly string selected;
        public Report(Archive log,string session,string issue) { selected=session; }
        public void ShowDialog(Home home) { Selected=selected; }
        public void Close() { }
        public void Dispose() { }
    }
    internal static class Camera
    {
        public static int Mode, Calls;
        public static TaskCompletionSource<byte[]> Late;
        public static Task<byte[]> CaptureAsync(CancellationToken token)
        {
            Calls++;
            if(Mode==2) throw new UnauthorizedAccessException();
            if(Mode==3) { Late=new TaskCompletionSource<byte[]>(); return Late.Task; }
            return Task.FromResult(new byte[]{11,22,33});
        }
    }

    internal static class Hello
    {
        public static int Calls;
        public static IntPtr Owner;
        public static string Availability;
        public static TaskCompletionSource<string> Response;
        public static void Reset()
        {
            Calls=0;
            Owner=IntPtr.Zero;
            Availability="Available";
            Response=new TaskCompletionSource<string>();
        }
        public static Task<string> AvailabilityAsync() { return Task.FromResult(Availability); }
        public static Task<string> VerifyAsync(IntPtr handle)
        {
            Owner=handle; Calls++;
            return Response.Task;
        }
    }

    internal static class Simulation
    {
        static readonly MethodInfo Tick = typeof(Guard).GetMethod("Tick",BindingFlags.NonPublic|BindingFlags.Instance);
        static void Check(bool ok, string message)
        {
            if(!ok) throw new Exception(message);
        }
        static void Step(Guard guard, Signals bus, int ms, bool input, Phase expected)
        {
            Stopwatch.Ms+=ms;
            if(input) ShieldWindow.Last.OnActivity();
            Tick.Invoke(guard,new object[]{null,EventArgs.Empty});
            bus.Return=bus.Away=false;
            Check(bus.State==expected,"Expected "+expected+" got "+bus.State);
        }

        static void Scenario(string name,int mode)
        {
            Options.ForceLock=name=="warning expiry";
            Stopwatch.Ms=0; Camera.Mode=mode; Camera.Calls=Platform.Locks=0;
            Platform.IsLocked=false; Platform.Focus=true;
            Report.Selected=null;
            var bus=new Signals();
            var log=new Archive(Platform.DataRoot);
            using(var guard=new Guard(bus,false))
            {
                bus.Away=true;
                Step(guard,bus,0,false,Phase.Guard);
                Check(ShieldWindow.Count==2 && Platform.Power==0x80000003u,"two screens, power request");
                string session=log.Sessions().Single();
                Home.Current.OnDisplay();
                Step(guard,bus,200,true,Phase.Guard);
                if(name=="close")
                {
                    ShieldWindow.Last.OnClose();
                    Step(guard,bus,100,false,Phase.Locking);
                    Check(Hello.Calls==0,"close must not initiate verification");
                }
                else if(name=="lost focus")
                {
                    Platform.Focus=false;
                    Step(guard,bus,100,false,Phase.Guard);
                    Step(guard,bus,651,false,Phase.Locking);
                }
                else
                {
                    Step(guard,bus,1100,true,Phase.Warn);
                    Step(guard,bus,100,true,Phase.Warn);
                    Check(Platform.Locks==0 && Camera.Calls==0,"buffer");
                    if(name=="single gesture")
                    {
                        Step(guard,bus,Flow.WarnMs,false,Phase.Guard);
                        Check(Platform.Locks==0 && Camera.Calls==0,"single input should never take a photo or lock");
                        Step(guard,bus,100,true,Phase.Warn);
                        Step(guard,bus,Flow.BufferMs+10,true,Phase.Locking);
                    }
                    else if(name=="warning expiry") Step(guard,bus,Flow.WarnMs,false,Phase.Locking);
                    else if(mode==3)
                    {
                        Step(guard,bus,Flow.BufferMs,true,Phase.Photo);
                        if(name=="lost focus during photo")
                        {
                            Platform.Focus=false;
                            Step(guard,bus,100,false,Phase.Locking);
                        }
                        else Step(guard,bus,Flow.PhotoMs+10,false,Phase.Locking);
                        Camera.Late.SetResult(new byte[]{44,55});
                    }
                    else Step(guard,bus,Flow.BufferMs,true,Phase.Locking);
                    Check(log.Read(session).Count(e=>e.Kind=="前台应用" && e.Detail=="MockApp")==1,"foreground deduplication");
                }
                Check(Platform.Locks==1 && Report.Selected==null,"request is not proof of lock");
                Step(guard,bus,600,false,Phase.Locking);
                if(name=="retry")
                {
                    Step(guard,bus,3501,false,Phase.Retry);
                    Step(guard,bus,5001,false,Phase.Locking);
                    Check(Platform.Locks==2,"retry");
                }
                Platform.IsLocked=true;
                Step(guard,bus,600,false,Phase.Locked);
                Step(guard,bus,1000,true,Phase.Locked);
                Check(Report.Selected==null,"report only after unlock");
                Check(Platform.Power==0x80000003u,"display request retained while locked");
                Platform.IsLocked=false;
                Step(guard,bus,600,false,Phase.Home);
                Check(Report.Selected==session && ShieldWindow.Count==0 && Platform.Power==0x80000000u,"return and report");
                Check(Camera.Calls==(mode==0?0:1),"camera invocation count");
                var entries=log.Read(session);
                Check(entries.First().Kind=="开始保护" && entries.Last().Kind=="已解锁" &&
                    entries.Any(e=>e.Kind=="系统已锁定"),"timeline");
                if(mode==1) Check(log.ReadPhoto(session).SequenceEqual(new byte[]{11,22,33}),"synthetic image");
                else Check(log.ReadPhoto(session)==null,"unexpected image");
                if(mode==2 || mode==3) Check(entries.Any(e=>e.Kind=="未保存照片"),"failure logged");
                log.Delete(session);
            }
            Console.WriteLine("PASS "+name);
        }

        static void OwnerScenario(string name)
        {
            Hello.Reset();
            Options.ForceLock=name=="owner from warning" || name=="canceled warning";
            Stopwatch.Ms=0; Camera.Mode=1; Camera.Calls=Platform.Locks=0;
            Platform.IsLocked=false; Platform.Focus=true;
            Report.Selected=null;
            var bus=new Signals();
            var log=new Archive(Platform.DataRoot);
            using(var guard=new Guard(bus,true))
            {
                string session=log.Sessions().Single();
                // No activity event for pointer travel over the shield or owner button.
                Step(guard,bus,4200,false,Phase.Guard);
                Check(ShieldWindow.Count==2 && Platform.Locks==0,"movement ignored");
                var shield=ShieldWindow.Last;
                if(Options.ForceLock) Step(guard,bus,200,true,Phase.Warn);
                if(name=="unavailable") Hello.Availability="NotConfiguredForUser";
                if(name=="signal")
                {
                    bus.Return=true;
                    Step(guard,bus,100,false,Phase.Verifying);
                }
                else shield.ClickOwner();
                if(name=="unavailable")
                {
                    Check(Hello.Calls==0 && bus.State==Phase.Guard,"unavailable stays protected");
                }
                else
                {
                    Check(Hello.Calls==1 && bus.State==Phase.Verifying,"single verification");
                    if(name!="signal") Check(Hello.Owner==shield.Handle,"correct display owner");
                    shield.ClickOwner();
                    Check(Hello.Calls==1,"duplicate requests ignored");
                    Platform.Focus=false;
                    Step(guard,bus,100,false,Phase.Verifying);
                    Step(guard,bus,1600,true,Phase.Verifying);
                    Check(Platform.Locks==0 && Report.Selected==null,"verification survives temporary focus loss");
                    Platform.Focus=true;
                }
                bool system=name=="system lock" || name=="late success" || name=="canceled warning" || name=="unrelated foreground";
                if(name=="canceled warning")
                {
                    Hello.Response.SetResult("Canceled");
                    Check(bus.State==Phase.Warn && Report.Selected==null,"cancel restores preexisting warning");
                    Step(guard,bus,Flow.WarnMs-1700,false,Phase.Locking);
                    Check(Platform.Locks==1,"original deadline preserved");
                    Platform.IsLocked=true;
                    Step(guard,bus,600,false,Phase.Locked);
                }
                else if(name=="system lock")
                {
                    Platform.IsLocked=true;
                    Step(guard,bus,600,false,Phase.Locked);
                    Hello.Response.SetResult("Verified");
                    Check(bus.State==Phase.Locked && Report.Selected==null,"system lock takes priority");
                }
                else if(name=="unrelated foreground")
                {
                    Platform.Focus=Platform.BrokerFocus=false;
                    Step(guard,bus,100,false,Phase.Verifying);
                    Step(guard,bus,1600,false,Phase.Locking);
                    Hello.Response.SetResult("Verified");
                    Check(bus.State==Phase.Locking && Platform.Locks==1,"unrelated foreground cannot replace Hello");
                    Platform.IsLocked=true;
                    Step(guard,bus,600,false,Phase.Locked);
                    Platform.Focus=Platform.BrokerFocus=true;
                }
                else if(name=="late success")
                {
                    Step(guard,bus,Flow.VerifyMs,false,Phase.Locking);
                    Hello.Response.SetResult("Verified");
                    Check(bus.State==Phase.Locking && Report.Selected==null && Platform.Locks==1,"late success ignored");
                    Platform.IsLocked=true;
                    Step(guard,bus,600,false,Phase.Locked);
                }
                if(system)
                {
                    Platform.IsLocked=false;
                    Step(guard,bus,600,false,Phase.Home);
                }
                else
                {
                    if(name=="cancel") Hello.Response.SetResult("Canceled");
                    if(name=="cancel" || name=="unavailable")
                    {
                        Step(guard,bus,1500,false,Phase.Guard);
                        Check(Platform.Locks==0 && Report.Selected==null && ShieldWindow.Count==2,"cancel/unavailable safe");
                        Hello.Reset();
                        shield.ClickOwner();
                        Check(bus.State==Phase.Verifying && Hello.Calls==1,"owner can retry");
                    }
                    Hello.Response.SetResult("Verified");
                    Check(bus.State==Phase.Home && Platform.Locks==0,"local authentication without locking");
                }
                Check(Report.Selected==session && ShieldWindow.Count==0 && Platform.Power==0x80000000u,"report after verified return");
                var entries=log.Read(session);
                Check(entries.Last().Kind==(system?"已解锁":"机主已验证"),"correct return record");
                if(!Options.ForceLock)
                    Check(!entries.Any(e=>e.Kind=="输入警告" || e.Kind=="前台应用"),"no false warning or verification caption");
                Check(Camera.Calls==0 && log.ReadPhoto(session)==null,"owner never photographed");
                log.Delete(session);
            }
            Console.WriteLine("PASS "+name);
        }

        public static void Main()
        {
            Platform.DataRoot=Path.Combine(Path.GetTempPath(),"AwayGuard-Sim-"+Guid.NewGuid().ToString("N"));
            Scenario("close",0);
            Scenario("single gesture",0);
            Scenario("warning expiry",0);
            Scenario("retry",0);
            Scenario("photo",1);
            Scenario("denied",2);
            Scenario("timeout with late frame",3);
            Scenario("lost focus",0);
            Scenario("lost focus during photo",3);
            OwnerScenario("owner");
            OwnerScenario("owner from warning");
            OwnerScenario("canceled warning");
            OwnerScenario("signal");
            OwnerScenario("cancel");
            OwnerScenario("unavailable");
            OwnerScenario("late success");
            OwnerScenario("system lock");
            OwnerScenario("unrelated foreground");
            Directory.Delete(Platform.DataRoot);
        }
    }
}
