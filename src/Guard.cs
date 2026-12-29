using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AwayGuard
{
    // A separate deadline still requests a lock if the UI is busy with I/O or the camera.
    internal sealed class Deadline : IDisposable
    {
        private readonly object gate=new object();
        private System.Threading.Timer timer;
        private int serial;
        private readonly Action action;
        internal Deadline(Action a) { action=a; }
        internal void Schedule(int ms)
        {
            lock (gate)
            {
                Cancel();
                int ticket=serial;
                timer=new System.Threading.Timer(delegate {
                    lock (gate)
                    {
                        if(ticket==serial) action();
                    }
                }, null, Math.Max(1,ms), Timeout.Infinite);
            }
        }
        internal void Cancel()
        {
            lock (gate)
            {
                serial++;
                if(timer!=null) timer.Dispose();
                timer=null;
            }
        }
        public void Dispose() { Cancel(); }
    }

    internal sealed class Guard : ApplicationContext
    {
        private readonly Home home;
        private readonly Archive log;
        private readonly Options settings;
        private readonly Signals signals;
        private readonly Flow flow = new Flow(Platform.Session);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly List<ShieldWindow> covers = new List<ShieldWindow>();
        private readonly System.Windows.Forms.Timer ticks = new System.Windows.Forms.Timer { Interval=100 };
        private readonly Deadline deadline = new Deadline(delegate { Platform.LockWorkStation(); });
        private CancellationTokenSource pending;
        private string key, issue, lastWindow;
        private int windowCount, retries, verificationId;
        private uint gestures;
        private long lastCheck, lastDisplay, lostFocus=-1, awayRequested=-1;
        private bool refreshing, changeScreens, arming, returning, dataError;
        private Report report;
        private long Now { get { return clock.ElapsedMilliseconds; } }
        private bool Active { get { return flow.State!=Phase.Home; } }

        internal Guard(Signals commands, bool startAway)
        {
            signals=commands;
            log=new Archive(Platform.DataRoot);
            settings=new Options(Platform.DataRoot);
            Size area=Screen.PrimaryScreen.WorkingArea.Size;
            float factor=Math.Min(Platform.GetDpiForSystem()/96f,Math.Min(area.Width/792f,area.Height/702f));
            home=new Home(settings,factor);
            try { settings.Load(); } catch { home.Note="无法读取设置，本次使用默认选项。"; }
            try { log.Prune(7); } catch { home.Note="过期记录清理失败，请检查档案目录。"; }
            home.OnAway=Arm;
            home.OnHistory=delegate { History(null); };
            home.OnPhotoHistory=delegate {
                if(Active || report!=null) return;
                try
                {
                    log.Prune(7);
                    string latest=log.Sessions().Find(log.HasPhoto);
                    if(latest!=null) { History(latest); return; }
                    home.Note="最近 7 天未找到拍照记录。";
                }
                catch { home.Note="未能打开拍照记录，请检查档案目录。"; }
                home.Invalidate();
            };
            home.OnReturn=CloseRequest;
            home.OnDisplay=delegate { changeScreens=true; };
            home.OnSession=delegate { lastCheck=-2000; };
            home.Guarding=()=>Active;
            home.FormClosed+=delegate { ExitThread(); };
            IntPtr handle=home.Handle;  // Register WTS even when launched directly in away mode.
            Application.ThreadException+=Unexpected;
            ticks.Tick+=Tick;
            ticks.Start();
            signals.Publish(Phase.Home);
            if(startAway) Arm();
            else home.Show();
        }

        private void Write(string kind,string detail)
        {
            try { log.Add(key,kind,detail); }
            catch { dataError=true; issue="部分记录写入失败，请检查本地可用空间和目录权限。"; }
        }

        private void History(string selected)
        {
            if (Active || report!=null) return;
            try { log.Prune(7); } catch { issue="未能清理过期档案。"; }
            using (var view=new Report(log,selected,issue))
            {
                report=view;
                try { view.ShowDialog(home); }
                finally { report=null; }
            }
        }

        private void Arm()
        {
            if(Active || arming || returning) return;
            if(report!=null) { awayRequested=Now; return; }
            if(!home.Enabled) return;
            arming=true;
            try
            {
                if(Platform.Locked()!=false)
                {
                    home.Note="无法核实会话状态。请按 Win + L 直接锁屏。";
                    home.Show(); home.Invalidate();
                    Platform.LockWorkStation();
                    return;
                }
                key=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture);
                issue=null; lastWindow=null; lostFocus=-1; retries=0; windowCount=0; dataError=false;
                gestures=0;
                flow.Arm(Now,gestures,settings.CameraOn,settings.LockOnce);
                home.Hide();
                Rebuild();
                if(settings.Bright && Platform.SetThreadExecutionState(0x80000003u)==0)
                    issue="系统未接受亮屏请求，屏幕可能按电源计划关闭。";
                Write("开始保护", "已开启屏幕遮罩。"+(settings.CameraOn ? "持续操作时尝试拍照。" : "拍照关闭。")+
                      (settings.Titles ? "记录应用和标题。" : "仅记录应用名。")+
                      (settings.LockOnce ? "单次输入也会锁屏。" : "单次输入只警告。"));
                if(!home.Registered) Write("会话检查","系统通知不可用，改为定时核实会话状态。");
                if(!String.IsNullOrEmpty(issue)) Write("状态提示",issue);
                signals.Publish(flow.State);
            }
            catch
            {
                issue="多屏遮罩未能正常显示，已请求系统锁屏。";
                if(Active) RequestLock(issue);
                else { Platform.LockWorkStation(); home.Note=issue; home.Show(); }
            }
            finally { arming=false; }
        }

        private void Rebuild()
        {
            changeScreens=false;
            var old=covers.ToArray();
            foreach(Screen screen in Screen.AllScreens)
            {
                var page=new ShieldWindow(screen.Bounds,settings.CameraOn,settings.Titles,CloseRequest,settings.LockOnce);
                page.OnOwner=Verify;
                page.OnActivity=delegate {
                    if(flow.State==Phase.Guard || flow.State==Phase.Warn) unchecked { gestures++; }
                };
                covers.Add(page);
                page.UpdateState(flow.State,Seconds());
                page.Present();
                page.Bounds=screen.Bounds;
                page.Refresh();
            }
            foreach(var page in old) { covers.Remove(page); page.Remove(); }
            if(covers.Count==0) throw new InvalidOperationException();
            if(flow.State!=Phase.Locked)
            {
                var primary=covers.Find(c=>c.Bounds.Contains(Screen.PrimaryScreen.Bounds.Location))??covers[0];
                primary.Activate();
                Platform.SetForegroundWindow(primary.Handle);
            }
        }

        private int Seconds()
        {
            return Math.Max(0,(int)Math.Ceiling((Flow.WarnMs-(Now-flow.Since))/1000.0));
        }

        private void PaintCovers(bool immediate)
        {
            foreach(var mask in covers)
            {
                mask.UpdateState(flow.State,Seconds());
                if(immediate) mask.Update();
            }
        }

        private void Tick(object sender,EventArgs args)
        {
            if(refreshing || arming) return;
            refreshing=true;
            try
            {
                if(signals.Away && !Active && awayRequested<0) awayRequested=Now;
                if(awayRequested>=0)
                {
                    if(Active) awayRequested=-1;
                    else if(Now-awayRequested>1500)
                    {
                        awayRequested=-1;
                        Platform.LockWorkStation();
                        home.Note="离开请求未能及时启动，已请求直接锁屏。";
                        home.Invalidate();
                    }
                    else if(!returning && report!=null) report.Close();
                    else if(!returning && home.Enabled) { awayRequested=-1; Arm(); }
                }
                if(signals.Return && Active && covers.Count>0) Verify(covers[0]);
                if(signals.Show && !Active && report==null && !returning)
                {
                    home.WindowState=FormWindowState.Normal;
                    home.Show(); home.Activate();
                }
                if(!Active) return;
                long now=Now;
                if(now-lastCheck>=500)
                {
                    lastCheck=now;
                    bool? locked=Platform.Locked();
                    if(locked.HasValue)
                    {
                        Phase previous=flow.State;
                        flow.Notify(Now,Platform.Session,locked.Value);
                        if(previous!=flow.State) { Transition(previous,""); return; }
                    }
                }
                if(flow.State==Phase.Locked) return;
                if(flow.State==Phase.Verifying)
                {
                    // Windows Hello owns focus. Do not observe it or count any authentication input.
                    if(Platform.VerificationForeground()) lostFocus=-1;
                    else if(lostFocus<0) lostFocus=now;
                    if(lostFocus>=0 && now-lostFocus>1500) RequestLock("身份验证时其他程序持续占用前台。");
                    else if(changeScreens && Array.Exists(Screen.AllScreens,screen=>!covers.Exists(c=>c.Bounds==screen.Bounds)))
                        RequestLock("验证时显示器发生变化，改用系统锁屏。");
                    else if(now-flow.Since>=Flow.VerifyMs) RequestLock("验证超时，请通过 Windows 解锁。");
                    return;
                }
                if(flow.State==Phase.Locking || flow.State==Phase.Retry)
                {
                    var prior=flow.State;
                    flow.Poll(now,0);
                    if(flow.State!=prior) Transition(prior,null);
                    return;
                }
                if(changeScreens || now-lastDisplay>1500)
                {
                    lastDisplay=now;
                    if(changeScreens || Array.Exists(Screen.AllScreens,screen=>
                        !covers.Exists(c=>c.Visible && c.Bounds==screen.Bounds && c.WindowState!=FormWindowState.Minimized)))
                        Rebuild();
                }
                if(Platform.HasFocus()) lostFocus=-1;
                else
                {
                    if(lostFocus<0) lostFocus=Now;
                    if(Now-lostFocus>=650 || flow.State==Phase.Photo)
                    {
                        string observed=Platform.Locked()==false ? Platform.OtherWindow(settings.Titles) : null;
                        RequestLock("遮罩失去焦点，跳过拍照并直接请求锁屏。");
                        if(observed!=null && observed!=lastWindow) Write("前台应用",observed);
                        return;
                    }
                }
                Phase before=flow.State;
                flow.Poll(Now,gestures);
                if(flow.State!=before) Transition(before,null);
                if(flow.State==Phase.Warn || flow.State==Phase.Photo)
                {
                    Observe();
                    PaintCovers(false);
                }
            }
            finally { refreshing=false; }
        }

        private void Observe()
        {
            if(windowCount>=24) return;
            string current=Platform.OtherWindow(settings.Titles);
            if(current==lastWindow) return;
            lastWindow=current;
            if(current!=null)
            {
                windowCount++;
                Write("前台应用",current);
            }
        }

        private void CloseRequest()
        {
            RequestLock("请求关闭保护窗口，需要 Windows 解锁。");
        }

        private async void Verify(ShieldWindow owner)
        {
            if(!covers.Contains(owner) || !flow.VerifyOwner(Now)) return;
            int attempt=++verificationId;
            string session=key;
            deadline.Schedule(Flow.VerifyMs);
            signals.Publish(Phase.Verifying);
            lostFocus=-1;
            foreach(var page in covers) page.Hint=null;
            PaintCovers(true);
            string result="Unavailable";
            try
            {
                string status=await Hello.AvailabilityAsync();
                if(attempt!=verificationId || key!=session || flow.State!=Phase.Verifying) return;
                if(status=="Available" && Platform.Locked()==false && covers.Contains(owner))
                    result=await Hello.VerifyAsync(owner.Handle);
            }
            catch(Exception) { result="Unavailable"; }
            if(attempt!=verificationId || key!=session || flow.State!=Phase.Verifying) return;
            bool? locked=Platform.Locked();
            if(locked==true)
            {
                flow.Notify(Now,Platform.Session,true);
                Transition(Phase.Verifying,null);
                return;
            }
            deadline.Cancel();
            bool success=locked==false && result=="Verified" && covers.Contains(owner);
            flow.FinishVerification(Now,gestures,success);
            if(flow.State==Phase.Guard || flow.State==Phase.Warn)
            {
                string hint=result=="Canceled" ? "验证已取消，可再次点击或按 Win + L 锁屏后解锁。" :
                    "未能验证，请重试或按 Win + L 锁屏后解锁。";
                foreach(var page in covers) { page.Hint=hint; page.Invalidate(); }
                owner.Activate();
                Platform.SetForegroundWindow(owner.Handle);
                lostFocus=-1;
            }
            Transition(Phase.Verifying,success ? null : "未完成机主验证。");
        }

        private void RequestLock(string reason)
        {
            Phase before=flow.State;
            flow.RequestLock(Now);
            if(before!=flow.State) Transition(before,reason);
        }

        private void Transition(Phase before,string reason)
        {
            signals.Publish(flow.State);
            switch(flow.State)
            {
                case Phase.Guard:
                    deadline.Cancel();
                    PaintCovers(true);
                    if(before==Phase.Verifying) Write("验证未完成","遮罩仍在保护，未拍照。");
                    else Write("恢复遮罩","10 秒内没有持续操作，继续保护并保持原有亮屏设置。");
                    break;
                case Phase.Warn:
                    if(flow.LockOnce) deadline.Schedule((int)(flow.DeadlineAt-Now));
                    PaintCovers(true);
                    if(before==Phase.Verifying) Write("验证未完成","保留原警告的锁屏截止时间。");
                    else Write("输入警告",Platform.HasFocus() ? "检测到输入，当前前台为保护遮罩。输入也可能来自机主或自动化程序。" : "收到输入，已发出警告。");
                    break;
                case Phase.Photo:
                    deadline.Schedule((int)(flow.DeadlineAt-Now));
                    PaintCovers(true);
                    Write("持续操作","警告 3 秒后仍有新输入，尝试拍摄一张照片。");
                    Observe();
                    TakePhoto(key);
                    break;
                case Phase.Locking:
                    // Never wait for camera cancellation or a file write before requesting the lock.
                    bool ok=Platform.LockWorkStation();
                    int error=ok ? 0 : Marshal.GetLastWin32Error();
                    deadline.Cancel();
                    CancelCapture();
                    PaintCovers(true);
                    if(before==Phase.Warn && flow.Repeated)
                    {
                        Write("持续操作",settings.CameraOn ? "接近锁屏时间，跳过拍照。" : "警告 3 秒后仍有新输入。");
                        Observe();
                    }
                    if(retries<3)
                        Write("请求锁屏",(reason??(before==Phase.Retry ? "再次请求锁屏。" :
                            before==Phase.Photo ? "拍照时间已到。" :
                            flow.Repeated ? "检测到持续操作。" : "警告已满 10 秒。"))+
                            (ok ? " 等待 Windows 确认。" : " 系统返回错误 "+error+"。"));
                    break;
                case Phase.Retry:
                    PaintCovers(true);
                    if(++retries<=3) Write("未确认锁定","尚未确认锁屏，将继续重试。");
                    break;
                case Phase.Locked:
                    deadline.Cancel();
                    CancelCapture();
                    // Keep the original display and system request until unlock. Windows lock policies take priority.
                    PaintCovers(false);
                    Write("系统已锁定","已核实当前 Windows 会话锁定。锁屏期间暂停检测。");
                    break;
                case Phase.Home:
                    deadline.Cancel();
                    CancelCapture();
                    if(settings.Bright) Platform.SetThreadExecutionState(0x80000000u);
                    returning=true;
                    foreach(var page in covers) page.Remove();
                    covers.Clear();
                    if(before==Phase.Verifying) Write("机主已验证","Windows Hello 已确认，离席保护结束，无需锁屏。");
                    else Write("已解锁","Windows 会话已解锁，离席保护结束。");
                    if(dataError) home.Note=issue;
                    home.WindowState=FormWindowState.Normal;
                    home.Show();
                    string finished=key;
                    home.BeginInvoke((Action)delegate {
                        returning=false;
                        if(key==finished && !Active) History(finished);
                    });
                    break;
            }
        }

        private void CancelCapture()
        {
            if(pending==null) return;
            var source=pending;
            pending=null;
            source.Cancel();
            Write("未保存照片","到达时间限制、收到返回请求或系统已锁定，拍摄已取消。");
        }

        private async void TakePhoto(string target)
        {
            if(!settings.CameraOn || flow.State!=Phase.Photo || Now>=flow.DeadlineAt || !Platform.HasFocus() || Platform.Locked()!=false)
            {
                RequestLock("无法核实拍摄条件，已跳过拍照。");
                return;
            }
            var token=new CancellationTokenSource();
            pending=token;
            token.CancelAfter(Math.Max(1,(int)(flow.DeadlineAt-Now)));
            byte[] jpeg=null;
            string error=null;
            try
            {
                try { jpeg=await Camera.CaptureAsync(token.Token); }
                catch(OperationCanceledException) { error="超过拍照时限。"; }
                catch(UnauthorizedAccessException) { error="Windows 拒绝相机权限。"; }
                catch(AmbiguousCameraException) { error="检测到多个彩色摄像头，无法确定唯一的前置设备，已跳过拍照。"; }
                catch(Exception ex) { error="摄像头不可用或无法共享。错误代码 0x"+ex.HResult.ToString("X8")+"。"; }
                if(target!=key || pending!=token || flow.State!=Phase.Photo) return;
                pending=null;
                if(token.IsCancellationRequested || Now>=flow.DeadlineAt) error="超过拍照时限。";
                if(Platform.Locked()!=false || !Platform.HasFocus()) error="会话状态或前台窗口已变化，已丢弃画面。";
                RequestLock("拍照尝试已结束。");
                if(error!=null || jpeg==null) Write("未保存照片",error??"没有获得画面。");
                else
                {
                    try { log.SavePhoto(target,jpeg); Write("已保存照片","一张照片已在本机加密保存。"); }
                    catch { Write("未保存照片","写入失败，请检查本地档案目录。"); }
                }
            }
            finally
            {
                if(jpeg!=null) Array.Clear(jpeg,0,jpeg.Length);
                token.Dispose();
            }
        }

        private void Unexpected(object sender, ThreadExceptionEventArgs args)
        {
            if(Active)
            {
                Platform.LockWorkStation();
                issue="保护运行异常，已请求系统锁屏。";
                RequestLock(issue);
            }
            else
            {
                home.Note="操作未完成，请重新打开离席保护。";
                home.Show(); home.Invalidate();
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                if(Active && flow.State!=Phase.Locked) Platform.LockWorkStation();
                ticks.Dispose();
                deadline.Dispose();
                Application.ThreadException-=Unexpected;
                if(Active && settings.Bright) Platform.SetThreadExecutionState(0x80000000u);
                if(!home.IsDisposed) home.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string operation=args.Length==0 ? "" : args[0].ToLowerInvariant();
            if(operation=="/status") return Signals.GetState();
            if(operation=="/return") return Signals.Send(operation);
            if(operation!="" && operation!="/away") return 3;
            try
            {
                using(var commands=new Signals())
                {
                    if(!commands.First) return Signals.Send(operation);
                    Platform.SetProcessDpiAwarenessContext(new IntPtr(-2));
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                    using(var app=new Guard(commands,operation=="/away")) Application.Run(app);
                }
                return 0;
            }
            catch(Exception ex)
            {
                if(operation=="/away" || Signals.GetState()>=10) Platform.LockWorkStation();
                MessageBox.Show("无法启动离席保护，请按 Win + L 锁屏。\n"+ex.Message,"离席保护",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return 4;
            }
        }
    }
}
