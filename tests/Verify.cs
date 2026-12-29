using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AwayGuard
{
    internal static class Verify
    {
        private static int checks;
        private static void Check(bool ok, string detail)
        {
            if(!ok) throw new InvalidOperationException(detail);
            checks++;
        }
        private static void Logic()
        {
            Check(CameraPolicy.Choose(new bool[0])==-1,"no camera");
            Check(CameraPolicy.Choose(new[]{false})==0,"one color device");
            Check(CameraPolicy.Choose(new[]{false,true,false})==1,"one front-facing device");
            foreach(var devices in new[]{new[]{false,false}, new[]{true,true}})
            {
                bool skipped=false;
                try { CameraPolicy.Choose(devices); }
                catch(AmbiguousCameraException) { skipped=true; }
                Check(skipped,"ambiguous camera skipped");
            }
            var flow=new Flow(3);
            flow.Arm(0,100,true);
            flow.Poll(100,101);
            flow.Poll(4000000,101);
            Check(flow.State==Phase.Guard,"settle and long quiet interval");
            flow.Poll(4000100,3);
            Check(flow.State==Phase.Warn,"non-monotonic timestamp");
            flow.Arm(4000123,4,false);
            Check(flow.WithPhoto && flow.Since==4000100,"duplicate away ignored");
            flow.Poll(4003099,4);
            flow.Poll(4003100,4);
            Check(flow.State==Phase.Warn,"no stale input");
            flow.Poll(4003101,5);
            Check(flow.State==Phase.Photo && flow.Repeated,"opt-in photo");
            flow.Poll(4005601,5);
            Check(flow.State==Phase.Locking,"capture timeout");
            flow.Notify(4006000,3,false);
            flow.Notify(4006001,4,true);
            Check(flow.State==Phase.Locking,"no unverified return");
            flow.Poll(4010000,6);
            Check(flow.State==Phase.Retry,"unconfirmed lock");
            flow.Poll(4015000,6);
            Check(flow.State==Phase.Locking,"retry lock");
            flow.Notify(4015100,3,true);
            flow.Notify(4015200,4,false);
            flow.RequestLock(4015300);
            flow.Poll(4080000,7);
            Check(flow.State==Phase.Locked,"foreign session");
            flow.Notify(4080100,3,false);
            Check(flow.State==Phase.Home,"verified return");
            flow.Arm(0,18,false);
            flow.Poll(1000,19);
            flow.Poll(4001,20);
            Check(flow.State==Phase.Locking && flow.Repeated,"opt out");
            flow=new Flow(7);
            flow.Arm(0,20,true,true);
            flow.Poll(1000,21);
            flow.Poll(11000,21);
            Check(flow.State==Phase.Locking && !flow.Repeated,"timeout without photo");
            flow=new Flow(7);
            flow.Arm(0,20,true,true);
            flow.Poll(1000,21);
            flow.Poll(9999,22);
            Check(flow.State==Phase.Photo && flow.DeadlineAt==11000,"photo cannot extend warning");
            flow.Poll(11000,22);
            Check(flow.State==Phase.Locking,"bounded late photograph");
            flow=new Flow(7);
            flow.Arm(0,1,true);
            flow.RequestLock(10);
            Check(flow.State==Phase.Locking && !flow.Repeated,"direct return via authentication only");
            using(var observed=new AutoResetEvent(false))
            using(var deadline=new Deadline(delegate { observed.Set(); }))
            {
                deadline.Schedule(100);
                deadline.Cancel();
                Check(!observed.WaitOne(180),"deadline canceled");
                deadline.Schedule(25);
                Check(observed.WaitOne(2000),"lock independent of UI");
            }
        }
        private static void MakeIcon(string file)
        {
            using(var output=new BinaryWriter(File.Create(file)))
            {
                int[] sizes={16,24,32,48,64,128,256};
                int offset=6+sizes.Length*16;
                output.Write((short)0); output.Write((short)1); output.Write((short)sizes.Length);
                foreach(int size in sizes)
                using(var bmp=new Bitmap(size,size))
                using(var g=Graphics.FromImage(bmp))
                using(var png=new MemoryStream())
                {
                    PaintKit.Setup(g,size/100f);
                    PaintKit.Box(g,PaintKit.Ink,0,0,100,100,23);
                    PaintKit.Shield(g,10,10,80,PaintKit.Mint,PaintKit.Ink,false);
                    bmp.Save(png,ImageFormat.Png);
                    output.Write((byte)size); output.Write((byte)size); output.Write((short)0);
                    output.Write((short)1); output.Write((short)32);
                    output.Write((int)png.Length); output.Write(offset);
                    long pos=output.BaseStream.Position;
                    output.BaseStream.Position=offset;
                    output.Write(png.ToArray());
                    offset+=(int)png.Length;
                    output.BaseStream.Position=pos;
                }
            }
        }
        private static void CreateHiddenHandles(Control control)
        {
            IntPtr handle=control.Handle;
            foreach(Control child in control.Controls) CreateHiddenHandles(child);
        }
        private static void Preview(Form form,string path)
        {
            Check(!form.Visible,"no screen interaction");
            CreateHiddenHandles(form);
            using(var img=new Bitmap(form.Width,form.Height))
            {
                form.DrawToBitmap(img,new Rectangle(0,0,img.Width,img.Height));
                img.Save(path,ImageFormat.Png);
            }
            Check(!form.Visible,"preview remained hidden");
        }
        // Invoke only this hidden form's event handlers. Never send desktop messages or inputs.
        private static void GestureTests(ShieldWindow cover)
        {
            int input=0,owner=0;
            cover.OnOwner=delegate { owner++; };
            cover.OnActivity=delegate { input++; };
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            Action<string,int,int> act=(name,x,y)=>{
                var args=new MouseEventArgs(MouseButtons.Left,1,x,y,name=="OnMouseWheel"?120:0);
                typeof(ShieldWindow).GetMethod(name,flags).Invoke(cover,new object[]{args});
            };
            var area=(RectangleF)typeof(ShieldWindow).GetField("returnArea",flags).GetValue(cover);
            int cx=(int)(area.X+area.Width/2),cy=(int)(area.Y+area.Height/2);
            for(int i=0;i<250;i++) act("OnMouseMove",i,i);
            Check(input==0 && owner==0,"cursor travel ignored");
            act("OnMouseDown",cx,cy);
            Check(input==0 && owner==0,"owner mouse down excluded");
            act("OnMouseUp",cx,cy);
            Check(input==0 && owner==1,"return clicks never counted as intrusion");
            act("OnMouseDown",cx,cy); act("OnMouseUp",10,10);
            Check(input==0 && owner==1,"drag out canceled");
            act("OnMouseDown",10,10); act("OnMouseUp",cx,cy);
            Check(input==1 && owner==1,"drag in never authorizes");
            for(int i=0;i<10;i++) act("OnMouseWheel",1,1);
            Check(input==2,"inertial scroll counted once");
            Message plain=Message.Create(cover.Handle,0x100,(IntPtr)Keys.A,IntPtr.Zero);
            Message repeat=Message.Create(cover.Handle,0x100,(IntPtr)Keys.A,(IntPtr)(1<<30));
            Message enter=Message.Create(cover.Handle,0x100,(IntPtr)Keys.Enter,IntPtr.Zero);
            cover.PreProcessMessage(ref plain);
            for(int i=0;i<20;i++) cover.PreProcessMessage(ref repeat);
            Check(input==3,"key autorepeat excluded");
            cover.PreProcessMessage(ref enter);
            Check(input==3 && owner==2,"enter routes only to verification");
            cover.UpdateState(Phase.Verifying,0);
            cover.PreProcessMessage(ref plain);
            act("OnMouseDown",cx,cy); act("OnMouseUp",cx,cy);
            Check(input==3 && owner==2,"duplicate input suppressed during verification");
        }

        private static void Connect()
        {
            using(var main=new Signals())
            {
                if(!main.First) throw new Exception("Signal channel already running");
                main.Publish(Phase.Guard);
                Check(Signals.GetState()==10,"published signal");
                using(var next=new Signals())
                {
                    Check(!next.First,"single user instance");
                    Check(Signals.Send("/away")==0 && main.Away && !main.Away,"away signal delivered once");
                    Check(Signals.Send("/return")==0 && main.Return,"request authentication signal");
                }
                main.Publish(Phase.Home);
                Check(Signals.GetState()==0,"unarmed");
            }
            Check(Signals.GetState()==1,"closed");
        }

        [STAThread]
        internal static void Main(string[] args)
        {
            Platform.SetProcessDpiAwarenessContext(new IntPtr(-2));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string preview=args[0];
            MakeIcon(args[1]);
            Logic();
            ArchiveTests.Run();
            Connect();
            Check(typeof(Platform).GetMethod("GetLastInputInfo",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)==null,
                "no global pointer monitoring");
            Check(Platform.DataRoot==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AwayGuard-Windows"),
                "per-user application data independent of executable path");
            var state=Platform.Locked();
            if(Environment.UserInteractive && Platform.Session>0) Check(state.HasValue,"WTS lock property");
            Console.WriteLine("WTS query OK, locked={0}, monitors={1}, DPI={2}",state,Screen.AllScreens.Length,Platform.GetDpiForSystem());
            string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            var archive=new Archive(root);
            var settings=new Options(root);
            Check(settings.Bright && !settings.CameraOn && !settings.Titles && !settings.LockOnce,"defaults");
            using(var form=new Home(settings,1))
            {
                Preview(form,Path.Combine(preview,"home.png"));
                Check(form.Registered,"WTS notifications");
            }
            settings.CameraOn=settings.Titles=settings.LockOnce=true;
            settings.Bright=false;
            settings.Save();
            settings=new Options(root);
            settings.Load();
            Check(!settings.Bright && settings.CameraOn && settings.Titles && settings.LockOnce,"preference round-trip");
            using(var form=new Home(settings,2))
                Preview(form,Path.Combine(preview,"large.png"));
            using(var cover=new ShieldWindow(new Rectangle(0,0,1024,680),true,false,delegate{}))
            {
                cover.UpdateState(Phase.Guard,0);
                Preview(cover,Path.Combine(preview,"guard.png"));
                GestureTests(cover);
                cover.UpdateState(Phase.Warn,8);
                Preview(cover,Path.Combine(preview,"warning.png"));
                cover.UpdateState(Phase.Verifying,0);
                Preview(cover,Path.Combine(preview,"verify.png"));
            }
            using(var report=new Report(archive,null,""))
                Preview(report,Path.Combine(preview,"empty.png"));
            string record=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",System.Globalization.CultureInfo.InvariantCulture);
            archive.Add(record,"开始保护","界面测试，未运行真实任务。");
            archive.Add(record,"已保存照片","测试占位档案。");
            archive.SavePhoto(record,new byte[] { 1,2,3 });
            Check(archive.Sessions().Find(archive.HasPhoto)==record,"photo shortcut resolves without decrypting");
            using(var report=new Report(archive,record,""))
            {
                Preview(report,Path.Combine(preview,"photo-history.png"));
                var field=typeof(Report).GetField("photo",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                Check(((Button)field.GetValue(report)).Enabled,"photo action enabled");
            }
            archive.Delete(record);
            Check(!archive.HasPhoto(record),"deleted record no longer appears in shortcut");
            File.Delete(Path.Combine(root,"preferences.dat"));
            Directory.Delete(root);
            Console.WriteLine("PASS {0} assertions plus archive suite, no live capture, no real lock.",checks);
        }
    }
}
