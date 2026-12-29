using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AwayGuard
{
    internal sealed class Report : Form
    {
        static readonly Color Ink = Color.FromArgb(16, 45, 55);
        static readonly Color Teal = Color.FromArgb(8, 125, 112);
        static readonly Color Muted = Color.FromArgb(79, 104, 114);
        static readonly Color Rust = Color.FromArgb(154, 69, 19);
        static readonly Color Paper = Color.FromArgb(244, 247, 248);

        readonly Archive archive;
        readonly string issue, reportedSession;
        readonly Button history = new Button();
        readonly ContextMenuStrip choices = new ContextMenuStrip();
        string Selected { get; set; }
        readonly Label heading = new Label(), summary = new Label(), problem = new Label(), hint = new Label();
        readonly Button photo = new Button(), remove = new Button(), done = new Button();
        readonly PictureBox preview = new PictureBox();
        readonly Timeline timeline;
        readonly float scale;
        readonly Font normal, bold, title;
        List<string> sessions = new List<string>();

        int Px(int x) { return (int)Math.Round(x * scale); }

        internal Report(Archive archive, string selectedSession, string issue)
        {
            this.archive = archive;
            this.issue = issue ?? "";
            reportedSession = selectedSession;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            Text = "离席记录";
            ShowIcon = false;
            MinimizeBox = false;
            KeyPreview = true;
            BackColor = Paper;
            ForeColor = Ink;
            using (Graphics g = CreateGraphics())
            {
                Size area = Screen.FromHandle(Handle).WorkingArea.Size;
                scale = Math.Min(g.DpiX / 96f, Math.Min(area.Width / 670f, area.Height / 490f));
            }
            normal = new Font("Microsoft YaHei UI", Px(14), GraphicsUnit.Pixel);
            Font = normal;
            bold = new Font(Font, FontStyle.Bold);
            title = new Font(Font.FontFamily, Px(23), FontStyle.Bold, GraphicsUnit.Pixel);
            timeline = new Timeline(this);
            Size available = Screen.FromHandle(Handle).WorkingArea.Size;
            MinimumSize = new Size(Px(632), Px(435));
            ClientSize = new Size(Math.Min(Px(808), available.Width - Px(24)),
                                  Math.Min(Px(564), available.Height - Px(64)));
            heading.Text = "离席记录";
            heading.Font = title;
            heading.TextAlign = ContentAlignment.MiddleLeft;
            history.AccessibleName = "选择离席开始时间";
            Configure(history, "选择离席时间", Ink, Color.White);
            choices.Font = normal;
            choices.ShowImageMargin = false;
            choices.ShowCheckMargin = true;
            history.Click += delegate { choices.Show(history, new Point(0, history.Height)); };
            summary.TextAlign = ContentAlignment.MiddleLeft;
            summary.Font = bold;
            summary.Padding = new Padding(Px(14), 0, 0, 0);
            problem.TextAlign = ContentAlignment.MiddleLeft;
            problem.ForeColor = Rust;
            problem.UseMnemonic = false;
            problem.AutoEllipsis = true;
            problem.Click += delegate { MessageBox.Show(this, problem.Text, "离席提示"); };
            hint.Text = "前台应用仅反映当时的窗口状态。记录无法确认操作者身份或实际阅读内容。";
            hint.TextAlign = ContentAlignment.MiddleLeft;
            hint.ForeColor = Muted;
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = Ink;
            preview.Visible = false;
            Configure(photo, "查看照片", Color.White, Teal);
            Configure(remove, "删除本次记录", Rust, Paper);
            Configure(done, "关闭", Color.White, Teal);
            photo.Click += delegate { TogglePhoto(); };
            remove.Click += delegate { DeleteSelected(); };
            done.Click += delegate { Close(); };
            Controls.AddRange(new Control[] { heading, history, summary, problem, timeline, preview, hint, photo, remove, done });
            Arrange();
            ClientSizeChanged += delegate { Arrange(); };
            Deactivate += delegate { HidePhoto(); };
            Reload(selectedSession);
        }

        void Configure(Button control, string caption, Color foreground, Color background)
        {
            control.Text = caption;
            control.BackColor = background;
            control.ForeColor = foreground;
            control.FlatStyle = FlatStyle.Flat;
            control.FlatAppearance.BorderSize = 0;
            control.Font = bold;
            control.Cursor = Cursors.Hand;
        }

        void Arrange()
        {
            int m = Px(24), w = ClientSize.Width - 2 * m, bottom = ClientSize.Height - Px(58);
            if (w < Px(365)) return;
            heading.SetBounds(m, Px(15), Px(170), Px(40));
            history.SetBounds(m + w - Px(277), Px(17), Px(277), Px(38));
            summary.SetBounds(m, Px(69), w, Px(45));
            int y = Px(126);
            if (problem.Text.Length > 0)
            {
                int height = TextRenderer.MeasureText(problem.Text, Font, new Size(w, Int32.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Px(8);
                height = Math.Min(height, Math.Max(Px(32), bottom - y - Px(110)));
                problem.SetBounds(m, y, w, height);
                y += height + Px(8);
            }
            timeline.SetBounds(m, y, w, Math.Max(Px(55), bottom - Px(45) - y));
            preview.Bounds = timeline.Bounds;
            hint.SetBounds(m, bottom - Px(43), w, Px(39));
            photo.SetBounds(m, bottom, Px(105), Px(37));
            remove.SetBounds(m + Px(119), bottom, Px(123), Px(37));
            done.SetBounds(m + w - Px(101), bottom, Px(101), Px(37));
        }

        void Reload(string selected)
        {
            HidePhoto();
            Selected = null;
            history.Visible = false;
            foreach (var item in choices.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
            try
            {
                sessions = archive.Sessions();
                foreach (string key in sessions)
                {
                    var stamp = DateTime.ParseExact(key, "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                    var choice = new ToolStripMenuItem("离开于  " + stamp.ToString("yyyy-MM-dd   HH:mm:ss", CultureInfo.InvariantCulture));
                    if(archive.HasPhoto(key)) choice.Text+="   · 有照片";
                    choice.Tag = key;
                    choice.Click += delegate { SelectSession(key); };
                    choices.Items.Add(choice);
                }
                if (selected != null && !sessions.Contains(selected))
                {
                    history.Text = "查看历史记录    ▾";
                    history.Visible = sessions.Count > 0;
                    ShowData(new List<Entry>(), "未找到本次离席记录。");
                }
                else SelectSession(selected ?? sessions.FirstOrDefault());
            }
            catch (Exception ex) { ShowData(new List<Entry>(), "无法读取档案。" + ex.Message); }
        }

        void SelectSession(string key)
        {
            HidePhoto();
            Selected = key;
            history.Visible = key != null;
            foreach (ToolStripMenuItem item in choices.Items)
            {
                item.Checked = key == (string)item.Tag;
                if (item.Checked) history.Text = item.Text.Replace("   · 有照片","") + "    ▾";
            }
            try { ShowData(Selected == null ? new List<Entry>() : archive.Read(Selected), ""); }
            catch (Exception ex) { ShowData(new List<Entry>(), "无法读取这次记录。" + ex.Message); }
        }

        void ShowData(List<Entry> events, string error)
        {
            problem.Text = string.Join("   ", new string[] { Selected == null || Selected == reportedSession ? issue : "", error }.Where(s => s.Length > 0));
            problem.Visible = problem.Text.Length != 0;
            bool repeated = events.Any(e => e.Kind == "持续操作");
            bool warned = events.Any(e => e.Kind == "输入警告");
            bool locked = events.Any(e => e.Kind == "系统已锁定");
            bool verified = events.Any(e => e.Kind == "机主已验证");
            bool alert = warned || repeated || problem.Text.Length > 0 || events.Any(e => e.Kind == "档案异常");
            summary.ForeColor = alert ? Rust : Ink;
            summary.BackColor = alert ? Color.FromArgb(255, 238, 218) : Color.FromArgb(221, 241, 237);
            summary.Text = Selected == null ? (error.Length == 0 ? "暂无离席记录" : "本次离席记录不可用") :
                (repeated ? "警告后仍有操作" : warned ? "检测到输入" : "未记录输入警告") +
                "     ·     " + (verified ? "机主验证通过" : locked ? "已确认锁屏" : "无锁屏确认记录") +
                "     ·     前台应用记录 " + events.Count(e => e.Kind == "前台应用") + " 条";
            remove.Enabled = Selected != null;
            photo.Enabled = Selected != null && error.Length==0 && archive.HasPhoto(Selected);
            photo.Text = photo.Enabled ? "查看照片" : "无照片";
            Arrange();
            timeline.Use(events, Selected == null && error.Length == 0 ? "离席保护结束后，可在这里回顾记录。" : "没有可读的事件记录。");
        }

        void TogglePhoto()
        {
            if (preview.Image != null) { HidePhoto(); return; }
            byte[] bytes = null;
            try
            {
                bytes = archive.ReadPhoto(Selected);
                if (bytes == null) throw new InvalidDataException("未找到这次离席的照片。");
                using (var stream = new MemoryStream(bytes))
                using (var image = Image.FromStream(stream, false, true))
                    preview.Image = new Bitmap(image);
                timeline.Hide();
                preview.Show();
                photo.Text = "隐藏照片";
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法查看照片"); }
            finally { if (bytes != null) Array.Clear(bytes, 0, bytes.Length); }
        }

        void HidePhoto()
        {
            var image = preview.Image;
            if (image == null) return;
            preview.Hide();
            preview.Image = null;
            image.Dispose();
            photo.Text = "查看照片";
            timeline.Show();
        }

        void DeleteSelected()
        {
            HidePhoto();
            string key = Selected;
            if (key == null || MessageBox.Show(this, history.Text.TrimEnd(' ', '▾') + "\n\n是否永久删除本次记录及照片？此操作无法撤销。",
                "删除记录", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { archive.Delete(key); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "删除未完成"); }
            Reload(null);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
            if (preview.Image != null) HidePhoto(); else Close();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (preview.Image != null) { preview.Image.Dispose(); preview.Image = null; }
                choices.Dispose();
                if (title != null) title.Dispose();
                if (normal != null) normal.Dispose();
                if (bold != null) bold.Dispose();
            }
            base.Dispose(disposing);
        }

        sealed class Timeline : Panel
        {
            readonly Report host;
            List<Entry> rows = new List<Entry>();
            readonly List<int> heights = new List<int>();
            string empty = "";
            const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
            int Px(int value) { return host.Px(value); }
            bool SpansDates { get { return rows.Count > 1 && rows[0].Time.Date != rows[rows.Count - 1].Time.Date; } }
            int TimeWidth { get { return SpansDates ? 137 : 80; } }
            int DetailWidth { get { return Math.Max(Px(40), Width - Px(162 + TimeWidth) - SystemInformation.VerticalScrollBarWidth); } }

            internal Timeline(Report report)
            {
                host = report;
                DoubleBuffered = true;
                AutoScroll = true;
                BackColor = Color.White;
                TabStop = true;
                AccessibleName = "事件时间线";
                SizeChanged += delegate { MeasureRows(); };
                MouseDown += delegate { Focus(); };
            }

            internal void Use(List<Entry> items, string emptyText)
            {
                rows = items;
                empty = emptyText;
                AutoScrollPosition = Point.Empty;
                MeasureRows();
            }

            void MeasureRows()
            {
                int total = 0;
                heights.Clear();
                using (Graphics graphics = CreateGraphics())
                foreach (Entry e in rows)
                {
                    int detail = (int)Math.Ceiling(graphics.MeasureString(e.Detail, Font, DetailWidth).Height);
                    int kind = TextRenderer.MeasureText(e.Kind, host.bold, new Size(Px(115), Int32.MaxValue), Wrap).Height;
                    int height = Math.Max(Px(50), Math.Max(detail, kind) + Px(22));
                    heights.Add(height);
                    total += height;
                }
                AutoScrollMinSize = new Size(0, total);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (rows.Count == 0)
                {
                    TextRenderer.DrawText(e.Graphics, empty, Font, ClientRectangle, Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
                int y = AutoScrollPosition.Y;
                using (var detailBrush = new SolidBrush(Ink))
                using (var centered = new StringFormat { LineAlignment = StringAlignment.Center })
                using (var line = new Pen(Paper, Px(1)))
                for (int i = 0; i < rows.Count; ++i)
                {
                    Entry item = rows[i];
                    int h = heights[i];
                    if (y > ClientSize.Height) break;
                    if (y + h >= 0)
                    {
                        Color accent = item.Kind == "输入警告" || item.Kind == "持续操作" || item.Kind == "档案异常" ? Rust : Teal;
                        TextRenderer.DrawText(e.Graphics, item.Time.ToString(SpansDates ? "MM-dd  HH:mm:ss" : "HH:mm:ss", CultureInfo.InvariantCulture), Font,
                            new Rectangle(Px(15), y, Px(TimeWidth), h), Muted, Wrap);
                        TextRenderer.DrawText(e.Graphics, item.Kind, host.bold, new Rectangle(Px(TimeWidth + 20), y, Px(115), h), accent, Wrap);
                        e.Graphics.DrawString(item.Detail, Font, detailBrush, new RectangleF(Px(TimeWidth + 140), y, DetailWidth, h), centered);
                        e.Graphics.DrawLine(line, Px(15), y+h-1, Width-Px(15), y+h-1);
                    }
                    y += h;
                }
            }
        }
    }
}
