using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PeekPwd
{
    static class Ui
    {
        // 以 96 DPI 为基准的缩放系数（WinForms 在部分缩放设置下 DeviceDpi 不准，用窗口实际 DPI）
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);

        public static float Scale(Control c)
        {
            float dpi = 0;
            try { if (c.IsHandleCreated) dpi = GetDpiForWindow(c.Handle); } catch { }
            if (dpi <= 0)
            {
                try { using (var g = c.CreateGraphics()) dpi = g.DpiX; } catch { }
            }
            if (dpi <= 0) dpi = 96;
            return dpi / 96f;
        }

        public static int Px(int design, float s) { return (int)Math.Round(design * s); }
    }

    /// <summary>只画一圈边框、点击穿透的取景框</summary>
    class FrameForm : Form
    {
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x20;        // WS_EX_TRANSPARENT 点击穿透
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW
                return cp;
            }
        }
    }

    /// <summary>取框阶段：跟随鼠标框出目标窗口，松开左键结束</summary>
    class Picker : IDisposable
    {
        readonly FrameForm frame = new FrameForm();
        readonly Timer timer = new Timer();
        IntPtr current = IntPtr.Zero;
        Point lastPoint = Point.Empty;
        public Action<IntPtr, Point> Done;

        public Picker()
        {
            frame.FormBorderStyle = FormBorderStyle.None;
            frame.ShowInTaskbar = false;
            frame.StartPosition = FormStartPosition.Manual;
            frame.TopMost = true;
            frame.BackColor = Color.FromArgb(46, 125, 233);
            frame.Bounds = new Rectangle(-2000, -2000, 0, 0);

            timer.Interval = 20;
            timer.Tick += Timer_Tick;

            frame.Show();
            timer.Start();
        }

        static void SetBorderRegion(Form f)
        {
            int w = f.Width, h = f.Height;
            if (w <= 4 || h <= 4) { f.Region = new Region(new Rectangle(0, 0, 0, 0)); return; }
            var r = new Region(new Rectangle(0, 0, w, h));
            r.Exclude(new Rectangle(2, 2, w - 4, h - 4));
            f.Region = r;
        }

        void Timer_Tick(object sender, EventArgs e)
        {
            lastPoint = Cursor.Position;
            if ((Control.MouseButtons & MouseButtons.Left) == 0) { Finish(); return; }

            var pt = new POINT(lastPoint.X, lastPoint.Y);
            IntPtr h = Native.WindowFromPoint(pt);

            if (h == IntPtr.Zero || h == frame.Handle)
            {
                if (current != IntPtr.Zero) { current = IntPtr.Zero; frame.Bounds = new Rectangle(-2000, -2000, 0, 0); }
                return;
            }

            if (h != current)
            {
                current = h;
                RECT r;
                if (Native.GetWindowRect(h, out r) && r.Right > r.Left && r.Bottom > r.Top)
                {
                    var rect = new Rectangle(r.Left, r.Top, Math.Max(4, r.Right - r.Left), Math.Max(4, r.Bottom - r.Top));
                    rect.Intersect(SystemInformation.VirtualScreen);
                    if (rect.Width > 4 && rect.Height > 4)
                    {
                        frame.Bounds = rect;
                        SetBorderRegion(frame);
                    }
                }
            }
        }

        void Finish()
        {
            timer.Stop();
            timer.Dispose();
            var pt = lastPoint;
            // 松手瞬间再取一次鼠标下的窗口，避免取样滞后取到滑过的窗口
            var h = Native.WindowFromPoint(new POINT(pt.X, pt.Y));
            if (h == IntPtr.Zero || h == frame.Handle) h = current;
            if (h != IntPtr.Zero && Native.IsWindow(h) && IsOwnWindow(h)) h = current;
            try { frame.Hide(); frame.Dispose(); } catch { }
            if (Done != null) Done(h, pt);
        }

        static bool IsOwnWindow(IntPtr h)
        {
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        public void Dispose()
        {
            try { timer.Stop(); timer.Dispose(); frame.Dispose(); } catch { }
        }
    }

    class DragPanel : Form
    {
        float s = 1f;
        Rectangle closeRect;
        readonly ToolTip tip = new ToolTip();

        public DragPanel()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(246, 250, 255);
            Font = new Font("微软雅黑", 9.5f);
            KeyPreview = true;

            s = Ui.Scale(this);
            Size = new Size(Ui.Px(196, s), Ui.Px(68, s));
            closeRect = new Rectangle(170, 4, 22, 22);

            tip.SetToolTip(this, "左键按住拖到密码框，松开即显示明文；右键可退出");

            MouseDown += DragPanel_MouseDown;
            MouseMove += DragPanel_MouseMove;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };

            var menu = new ContextMenuStrip();
            menu.Items.Add("使用说明", null, delegate
            {
                using (var f = new InfoForm("使用说明",
                    "1. 左键按住这个蓝色小框，拖到密码输入框上，松手即可看到明文。\r\n" +
                    "2. 拖动过程中蓝色方框会框住将要读取的控件。\r\n" +
                    "3. 取到内容后可点“复制”；按 Esc 或右键菜单“退出”可关闭本工具。"))
                    f.ShowDialog(this);
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { Close(); });
            ContextMenuStrip = menu;
        }

        float S { get { return s; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(246, 250, 255));
            g.ScaleTransform(S, S);

            var rect = new Rectangle(1, 1, 194, 66);
            using (var path = Round(rect, 10))
            {
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(46, 125, 233), 1.4f)) g.DrawPath(p, path);
            }

            const int cx = 34, cy = 34;
            using (var p = new Pen(Color.FromArgb(46, 125, 233), 1.6f))
            {
                g.DrawEllipse(p, cx - 11, cy - 11, 22, 22);
                g.DrawEllipse(p, cx - 3, cy - 3, 6, 6);
                g.DrawLine(p, cx - 20, cy, cx - 13, cy);
                g.DrawLine(p, cx + 13, cy, cx + 20, cy);
                g.DrawLine(p, cx, cy - 20, cx, cy - 13);
                g.DrawLine(p, cx, cy + 13, cx, cy + 20);
            }

            using (var b = new SolidBrush(Color.FromArgb(32, 45, 60)))
                g.DrawString("拖到密码框", Font, b, new PointF(58, 17));

            using (var b = new SolidBrush(Color.FromArgb(140, 155, 170)))
            using (var f2 = new Font("微软雅黑", 8f))
                g.DrawString("按住拖到框上再松手", f2, b, new PointF(58, 40));

            using (var b = new SolidBrush(Color.FromArgb(150, 165, 180)))
            using (var f3 = new Font("微软雅黑", 10f, FontStyle.Bold))
            {
                var sz = g.MeasureString("×", f3);
                g.DrawString("×", f3, b, new PointF(closeRect.X + (closeRect.Width - sz.Width) / 2,
                                                  closeRect.Y + (closeRect.Height - sz.Height) / 2));
            }
        }

        static GraphicsPath Round(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        Rectangle ScaledClose()
        {
            return new Rectangle(Ui.Px(closeRect.X, S), Ui.Px(closeRect.Y, S),
                                 Ui.Px(closeRect.Width, S), Ui.Px(closeRect.Height, S));
        }

        void DragPanel_MouseMove(object sender, MouseEventArgs e)
        {
            Cursor = ScaledClose().Contains(e.Location) ? Cursors.Default : Cursors.Hand;
        }

        void DragPanel_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                // 右键按住可以把这个小框挪到别处
                Native.ReleaseCapture();
                Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            if (ScaledClose().Contains(e.Location)) { Close(); return; }

            Hide();
            var picker = new Picker();
            picker.Done = delegate(IntPtr h, Point pt)
            {
                picker.Dispose();
                Show();
                Activate();
                ShowResult(h, pt);
            };
        }

        void ShowResult(IntPtr h, Point pt)
        {
            if (h == IntPtr.Zero)
            {
                using (var f = new InfoForm("没有选中窗口", "请重新按住拖动，松手时鼠标要停在密码框里面。"))
                    f.ShowDialog(this);
                return;
            }
            var r = PwdExtractor.FromWindow(h, new POINT(pt.X, pt.Y));
            using (var f = new ResultForm(r)) f.ShowDialog(this);
        }
    }

    class InfoForm : Form
    {
        public InfoForm(string title, string msg)
        {
            AutoScaleMode = AutoScaleMode.None;
            float s = Ui.Scale(this);
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false; TopMost = true;
            ClientSize = new Size(Ui.Px(430, s), Ui.Px(180, s));
            Font = new Font("微软雅黑", 9.5f);

            var lbl = new Label
            {
                Text = msg, Left = Ui.Px(18, s), Top = Ui.Px(16, s),
                Width = Ui.Px(394, s), Height = Ui.Px(104, s), AutoSize = false
            };
            var btn = new Button
            {
                Text = "知道了", DialogResult = DialogResult.OK,
                Width = Ui.Px(90, s), Height = Ui.Px(30, s)
            };
            btn.Left = (ClientSize.Width - btn.Width) / 2;
            btn.Top = ClientSize.Height - btn.Height - Ui.Px(14, s);
            AcceptButton = btn;
            Controls.Add(lbl); Controls.Add(btn);
        }
    }

    class ResultForm : Form
    {
        public ResultForm(ExtractResult r)
        {
            AutoScaleMode = AutoScaleMode.None;
            float s = Ui.Scale(this);
            Text = r.Ok ? "取到的内容" : "没取到文字";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false; TopMost = true;
            ClientSize = new Size(Ui.Px(470, s), Ui.Px(244, s));
            Font = new Font("微软雅黑", 9.5f);

            var box = new TextBox
            {
                Left = Ui.Px(16, s), Top = Ui.Px(14, s),
                Width = Ui.Px(438, s), Height = Ui.Px(64, s),
                Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Horizontal,
                Font = new Font("Consolas", 15f, FontStyle.Bold),
                BackColor = Color.FromArgb(248, 251, 255),
                Text = r.Ok ? r.Text : ""
            };
            box.SelectAll();

            string info;
            if (r.Ok)
            {
                info = string.Format("控件：{0}    进程：{1}    取值方式：{2}{3}",
                    r.ClassName, r.ProcessName, r.Method,
                    r.IsPasswordStyle ? "    密码输入框：是" : "");
            }
            else
            {
                info = "原因：" + r.Reason + "\r\n建议：先点一下密码框让它获得焦点，再拖一次；如果还是空的，说明这个框是程序自绘的，系统接口读不到明文。";
            }
            var lbl = new Label
            {
                Left = Ui.Px(16, s), Top = Ui.Px(86, s),
                Width = Ui.Px(438, s), Height = Ui.Px(92, s),
                Text = info, ForeColor = r.Ok ? Color.FromArgb(110, 125, 140) : Color.FromArgb(200, 80, 60)
            };

            var copy = new Button { Text = "复制", Width = Ui.Px(96, s), Height = Ui.Px(32, s), Left = Ui.Px(16, s), Top = Ui.Px(190, s), Enabled = r.Ok };
            copy.Click += delegate
            {
                try { Clipboard.SetText(r.Text); copy.Text = "已复制"; } catch { copy.Text = "复制失败"; }
            };
            var close = new Button { Text = "关闭", Width = Ui.Px(96, s), Height = Ui.Px(32, s), Left = Ui.Px(124, s), Top = Ui.Px(190, s), DialogResult = DialogResult.OK };

            Controls.Add(box); Controls.Add(lbl); Controls.Add(copy); Controls.Add(close);
            AcceptButton = close; CancelButton = close;
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var panel = new DragPanel();
            Application.Run(panel);
        }
    }
}