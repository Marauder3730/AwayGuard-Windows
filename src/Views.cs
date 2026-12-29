using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AwayGuard
{
    internal static class PaintKit
    {
        internal static readonly Color Ink=C(0x102D37), Teal=C(0x087D70), Paper=C(0xF4F7F8),
            Dim=C(0x526973), Pale=C(0xBDD4D6), Mint=C(0x83F2CC), Gold=C(0xFFC082);
        internal static Color C(int rgb) { return Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255); }
        internal static void Setup(Graphics g, float scale)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale,scale);
        }
        internal static void Text(Graphics g, string s, float size, Color color, float x, float y,
            float w, float h, bool bold=false, bool center=false)
        {
            using (var type = new Font("Microsoft YaHei UI",size,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var fmt = new StringFormat(StringFormatFlags.NoWrap))
            {
                fmt.LineAlignment = StringAlignment.Center;
                fmt.Alignment = center ? StringAlignment.Center : StringAlignment.Near;
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(s,type,brush,new RectangleF(x,y,w,h),fmt);
            }
        }
        internal static GraphicsPath Round(float x,float y,float w,float h,float r)
        {
            float d=r*2;
            var p=new GraphicsPath();
            p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
            p.AddArc(x+w-d,y+h-d,d,d,0,90); p.AddArc(x,y+h-d,d,d,90,90);
            p.CloseFigure();
            return p;
        }
        internal static void Box(Graphics g, Color color,float x,float y,float w,float h,float radius)
        {
            using(var b=new SolidBrush(color))
            using(var p=Round(x,y,w,h,radius)) g.FillPath(b,p);
        }
        internal static void Shield(Graphics g,float x,float y,float size,Color accent,Color mark,bool warning)
        {
            var saved=g.Save();
            g.TranslateTransform(x,y); g.ScaleTransform(size/100f,size/100f);
            using(var shape=new GraphicsPath())
            using(var b=new SolidBrush(accent))
            using(var p=new Pen(mark,8))
            {
                shape.AddLine(50,3,91,19);
                shape.AddBezier(91,19,93,62,86,79,50,97);
                shape.AddBezier(50,97,14,79,7,62,9,19); shape.CloseFigure();
                g.FillPath(b,shape);
                p.LineJoin=LineJoin.Round; p.StartCap=p.EndCap=LineCap.Round;
                if (warning) { g.DrawLine(p,50,30,50,52); g.DrawLine(p,50,68,50,68.5f); }
                else g.DrawLines(p,new[]{new Point(31,49),new Point(45,63),new Point(70,36)});
            }
            g.Restore(saved);
        }
        internal static void Rings(Graphics g,float cx,float cy,int start,int count,int gap,Color color)
        {
            for(int i=0;i<count;i++)
            {
                int r=start+i*gap;
                using(var p=new Pen(Color.FromArgb(75-i*60/count,color),1.1f))
                    g.DrawEllipse(p,cx-r,cy-r,2*r,2*r);
            }
        }
    }

    // Standard button semantics and tab navigation, painted at the window's actual scale.
    internal sealed class ActionButton : Button
    {
        private bool hover;
        private readonly float width, height;
        private readonly Action<Graphics,bool> render;
        internal ActionButton(Control parent, string label, float scale, int x,int y,int w,int h,
            Action<Graphics,bool> painter, Action clicked)
        {
            render=painter; width=w; height=h;
            Text=AccessibleName=label; FlatStyle=FlatStyle.Flat; TabStop=true;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            Bounds=new Rectangle((int)(x*scale),(int)(y*scale),(int)(w*scale),(int)(h*scale));
            Click+=delegate { clicked(); };
            parent.Controls.Add(this);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover=true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            PaintKit.Setup(g,ClientSize.Width/width);
            render(g,hover);
            if (Focused && ShowFocusCues)
                using(var pen=new Pen(PaintKit.C(0xE79344),2) { DashStyle=DashStyle.Dot })
                using(var shape=PaintKit.Round(3,3,width-6,height-6,8))
                    g.DrawPath(pen,shape);
        }
    }

    internal sealed class Home : Form
    {
        private readonly float factor;
        private readonly Options options;
        internal Action OnAway, OnHistory, OnPhotoHistory, OnSession, OnDisplay, OnReturn;
        internal Func<bool> Guarding;
        internal string Note;
        internal bool Registered;
        internal Home(Options preferences,float scale)
        {
            options=preferences; factor=scale;
            Text="AwayGuard  ·  离席保护  2.1.0"; AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterScreen; FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false; DoubleBuffered=true; BackColor=PaintKit.Paper;
            ClientSize=new Size((int)(760*factor),(int)(618*factor));
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            new ActionButton(this,"我离开了",factor,52,189,170,46,(g,hover)=>{
                g.Clear(PaintKit.Ink);
                PaintKit.Box(g,hover?PaintKit.C(0xB8F9E3):PaintKit.Mint,0,0,170,46,12);
                PaintKit.Text(g,"我离开了",16,PaintKit.Ink,20,0,105,46,true);
                using(var pen=new Pen(PaintKit.Ink,2))
                {
                    g.DrawLine(pen,127,23,146,23);
                    g.DrawLines(pen,new[]{new Point(139,16),new Point(146,23),new Point(139,30)});
                }
            },()=>{if (OnAway!=null) OnAway();});
            new ActionButton(this,"最近拍照记录",factor,446,17,138,38,(g,hover)=>{
                g.Clear(PaintKit.Paper);
                PaintKit.Box(g,hover?PaintKit.C(0xC8EDE5):PaintKit.C(0xE0F1EE),0,0,138,38,10);
                PaintKit.Text(g,"最近拍照记录",14,PaintKit.Teal,0,0,138,38,true,true);
            },()=>{if(OnPhotoHistory!=null) OnPhotoHistory();});
            new ActionButton(this,"查看离席记录",factor,596,17,138,38,(g,hover)=>{
                g.Clear(PaintKit.Paper);
                PaintKit.Box(g,hover?PaintKit.C(0xC8EDE5):PaintKit.C(0xE0F1EE),0,0,138,38,10);
                PaintKit.Text(g,"查看离席记录",14,PaintKit.Teal,0,0,138,38,true,true);
            },()=>{if(OnHistory!=null) OnHistory();});
            Setting(0,"保持亮屏","离席期间请求屏幕常亮、防止自动睡眠。系统锁屏后可能息屏。");
            Setting(1,"警告后仍操作时拍一张照片","仅限已获许可的场所。会在遮罩上明确告知，不录音、不识别人脸。");
            Setting(2,"同时记录前台窗口标题","默认只记应用名称。标题可能包含文件名、聊天对象或网页名称。");
            Setting(3,"单次输入也锁屏","开启后，警告满 10 秒就锁屏。关闭时，单次误触只会触发警告。");
        }
        private bool Flag(int i) { return i==0 ? options.Bright : i==1 ? options.CameraOn : i==2 ? options.Titles : options.LockOnce; }
        private void Toggle(int i)
        {
            bool value=!Flag(i);
            if (i==0) options.Bright=value;
            if (i==1) options.CameraOn=value;
            if (i==2) options.Titles=value;
            if (i==3) options.LockOnce=value;
            try { options.Save(); Note=null; }
            catch { Note="设置仅本次有效，未能保存到本机。"; }
            Invalidate(true);
        }
        private void Setting(int i,string label,string sub)
        {
            var button = new ActionButton(this,label,factor,38,277+70*i,684,70,(g,hover)=>{
                g.Clear(hover?PaintKit.C(0xF2FAF8):Color.White);
                PaintKit.Text(g,label,15,PaintKit.Ink,12,7,568,26,true);
                PaintKit.Text(g,sub,13,PaintKit.Dim,12,34,582,24);
                bool on=Flag(i);
                PaintKit.Box(g,on?PaintKit.Teal:PaintKit.C(0x94A8AC),621,22,47,26,13);
                g.FillEllipse(Brushes.White,on?645:624,25,20,20);
                if(i>0) using(var p=new Pen(PaintKit.C(0xE5EEEE))) g.DrawLine(p,13,0,668,0);
            },()=>Toggle(i));
            button.AccessibleDescription=sub;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics; PaintKit.Setup(g,factor);
            PaintKit.Shield(g,25,20,32,PaintKit.Teal,Color.White,false);
            PaintKit.Text(g,"离席保护",20,PaintKit.Ink,65,14,120,44,true);
            PaintKit.Text(g,"AwayGuard",14,PaintKit.Dim,161,15,150,44);
            PaintKit.Box(g,PaintKit.Ink,26,69,708,190,19);
            var save=g.Save();
            using(var p=PaintKit.Round(26,69,708,190,19)) g.SetClip(p);
            PaintKit.Rings(g,605,164,62,8,24,PaintKit.Mint);
            PaintKit.Shield(g,561,120,88,PaintKit.Mint,PaintKit.Ink,false);
            g.Restore(save);
            PaintKit.Text(g,"离开时，先遮住所有屏幕",25,Color.White,50,88,455,43,true);
            PaintKit.Text(g,options.LockOnce ? "移动鼠标不会报警，其他操作触发警告后 10 秒锁屏。" : "移动鼠标不报警。警告 3 秒后继续操作才会锁屏。",14,PaintKit.Pale,50,130,475,26);
            PaintKit.Text(g,"回来点「我是机主」，通过 Windows Hello 即可继续。",14,PaintKit.Pale,50,153,475,26);
            PaintKit.Box(g,Color.White,26,271,708,292,16);
            PaintKit.Text(g,Note??"记录仅在本机加密保存，保留最近 7 天。需要立即防止他人访问时，请直接按 Win + L。",13,
                Note==null ? PaintKit.Dim : PaintKit.C(0xA54A18),23,571,714,35,false,true);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Registered=Platform.WTSRegisterSessionNotification(Handle,0);
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if(Registered) Platform.WTSUnRegisterSessionNotification(Handle);
            Registered=false;
            base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg==0x2b1 && m.LParam.ToInt64()==Platform.Session && OnSession!=null)
                OnSession();
            if (m.Msg==0x7e && OnDisplay!=null) OnDisplay();
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing && Guarding!=null && Guarding())
            {
                e.Cancel=true;
                if (OnReturn!=null) OnReturn();
            }
            base.OnFormClosing(e);
        }
    }

    internal sealed class ShieldWindow : Form
    {
        private readonly Action closeRequest;
        internal Action<ShieldWindow> OnOwner;
        internal Action OnActivity;
        internal string Hint;
        private bool exiting, ownerDown, scrolled;
        private int lastScroll;
        private readonly bool photo, titles, lockOnce;
        private RectangleF returnArea;
        private Phase state;
        private int seconds;
        internal ShieldWindow(Rectangle bounds,bool camera,bool captions,Action onClose,bool lockAfterOne=false)
        {
            photo=camera; titles=captions; closeRequest=onClose; lockOnce=lockAfterOne;
            Text="离席保护"; ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None; StartPosition=FormStartPosition.Manual;
            DoubleBuffered=true; BackColor=PaintKit.Ink;
            Bounds=bounds;
        }
        internal void Present()
        {
            TopMost=true;
            Show();
        }
        internal void Remove()
        {
            exiting=true; Close(); Dispose();
        }
        internal void UpdateState(Phase phase,int remaining)
        {
            if(state==phase && seconds==remaining) return;
            state=phase; seconds=remaining;
            Invalidate();
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; closeRequest(); }
            base.OnFormClosing(e);
        }
        private bool CanAct { get { return state==Phase.Guard || state==Phase.Warn; } }
        private void Gesture()
        {
            if (CanAct && OnActivity!=null) OnActivity();
        }
        private void OwnerClick()
        {
            if(CanAct && OnOwner!=null) OnOwner(this);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            ownerDown=e.Button==MouseButtons.Left && returnArea.Contains(e.X,e.Y) && CanAct;
            if(!ownerDown) Gesture();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool verify=ownerDown && e.Button==MouseButtons.Left && returnArea.Contains(e.X,e.Y);
            ownerDown=false;
            base.OnMouseUp(e);
            if(verify) OwnerClick();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int now=Environment.TickCount;
            if(!scrolled || unchecked((uint)(now-lastScroll))>850u) Gesture();
            scrolled=true;
            lastScroll=now;
            base.OnMouseWheel(e);
        }

        // Only messages targeted at this cover are handled. No system-wide hooks.
        public override bool PreProcessMessage(ref Message m)
        {
            if(m.Msg==0x100 || m.Msg==0x104)
            {
                Keys key=(Keys)m.WParam.ToInt32();
                bool repeated=(m.LParam.ToInt64() & (1L<<30))!=0;
                if(key==Keys.F4 && m.Msg==0x104) return base.PreProcessMessage(ref m);
                if(!repeated)
                {
                    if(key==Keys.Enter && m.Msg==0x100) OwnerClick();
                    else if(key!=Keys.ControlKey && key!=Keys.ShiftKey && key!=Keys.Menu &&
                        key!=Keys.LWin && key!=Keys.RWin) Gesture();
                }
                return true;
            }
            return base.PreProcessMessage(ref m);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            float ratio=Math.Min(ClientSize.Width/760f,ClientSize.Height/550f);
            float scale=Math.Min(ratio,Platform.GetDpiForSystem()/96f*1.12f);
            if(scale<=0) return;
            g.TranslateTransform((ClientSize.Width-760*scale)/2f,(ClientSize.Height-550*scale)/2f);
            PaintKit.Setup(g,scale);
            bool warn=state==Phase.Warn || state==Phase.Photo || state==Phase.Retry;
            Color accent=warn ? PaintKit.Gold : PaintKit.Mint;
            PaintKit.Rings(g,380,115,69,4,12,accent);
            PaintKit.Shield(g,335,70,90,accent,PaintKit.Ink,warn);
            string heading="机主已离开", sub="电脑仍在运行，请勿操作。";
            string notice=photo ? "警告后仍操作将尝试拍摄一张照片，并锁屏。" : "检测到操作将发出警告，继续操作将锁屏。";
            if(state==Phase.Verifying)
            {
                heading="正在验证机主";
                sub="请在 Windows Hello 中完成验证。";
                notice="验证通过后可继续工作，无需锁屏。";
            }
            else if(state==Phase.Warn)
            {
                heading="请停止操作";
                sub=lockOnce ? "已检测到输入，"+seconds+" 秒后将自动锁屏。" : "请勿继续使用这台电脑。";
                notice=photo ? "继续操作将尝试拍摄一张照片，并锁屏。" : "继续操作将触发系统锁屏。";
            }
            else if(state==Phase.Photo)
            {
                heading="正在尝试拍照"; sub="检测到持续操作，即将锁屏。"; notice="仅拍摄一张照片，保存在本机。";
            }
            else if(state==Phase.Locking || state==Phase.Locked)
            {
                heading=state==Phase.Locking ? "正在锁屏" : "系统已锁定";
                sub="请使用 Windows 验证身份。"; notice="";
            }
            else if(state==Phase.Retry)
            {
                heading="未确认锁屏"; sub="正在重试，请按 Win + L 手动锁屏。"; notice="";
            }
            PaintKit.Text(g,heading,41,Color.White,0,227,760,66,true,true);
            PaintKit.Text(g,sub,21,accent,0,299,760,39,true,true);
            PaintKit.Text(g,notice,17,Color.White,0,350,760,32,false,true);
            PaintKit.Text(g,state==Phase.Verifying ? "验证期间暂停记录操作和拍照。" :
                titles ? "操作时间、前台应用和窗口标题会记录在本机。" : "操作时间和前台应用名称会记录在本机。",
                15,PaintKit.Pale,0,383,760,30,false,true);
            returnArea=RectangleF.Empty;
            if(!CanAct) return;
            if(Hint!=null) PaintKit.Text(g,Hint,15,PaintKit.Gold,0,418,760,28,false,true);
            PaintKit.Box(g,PaintKit.Mint,140,462,480,58,14);
            returnArea=new RectangleF((ClientSize.Width-480*scale)/2f,(ClientSize.Height-550*scale)/2f+462*scale,480*scale,58*scale);
            PaintKit.Text(g,"我是机主   ·   使用 Windows Hello 继续",17,PaintKit.Ink,140,462,480,58,true,true);
            PaintKit.Text(g,"也可以按 Enter 验证，或按 Win + L 锁屏后解锁",13,PaintKit.Pale,0,522,760,28,false,true);
        }
    }
}
