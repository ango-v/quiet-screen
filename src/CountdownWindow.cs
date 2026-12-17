using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>屏幕右下角的悬浮倒计时（分层窗口：逐像素透明 + 柔和投影）。</summary>
    public sealed class CountdownWindow : Form
    {
        const int CW = 264;     // 面板宽（设计像素）
        const int CH = 92;      // 面板高
        const int PAD = 16;     // 投影留白

        public event EventHandler CancelRequested;

        int seconds;
        int mode;
        bool privacy;
        bool colonOn = true;
        bool hover;
        Timer blink;
        Bitmap canvas;

        public CountdownWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.Black;
            DoubleBuffered = true;
            Size = new Size(Dpi.I(CW + PAD * 2), Dpi.I(CH + PAD * 2));
            Opacity = 1.0;

            blink = new Timer();
            blink.Interval = 500;
            blink.Tick += delegate
            {
                colonOn = !colonOn;
                Render();
            };
            PlaceBottomRight();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
                cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        public void PlaceBottomRight()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x = wa.Right - Width - Dpi.I(22);
            int y = wa.Bottom - Height - Dpi.I(20);
            Location = new Point(x, y);
        }

        public void ShowNoActivate()
        {
            colonOn = true;
            PlaceBottomRight();
            if (!Visible) Show();
            if (privacy) Native.ExcludeFromCapture(Handle);
            Render();
            if (!privacy) blink.Start();
        }

        public new void Hide()
        {
            blink.Stop();
            base.Hide();
        }

        public void SetState(int totalSeconds, int m)
        {
            privacy = false;
            seconds = totalSeconds < 0 ? 0 : totalSeconds;
            mode = m;
            Render();
        }

        /// <summary>切换成"防窥中"胶囊：这个胶囊自身也不进远程捕获，只有本机看得到。</summary>
        public void SetPrivacy()
        {
            privacy = true;
            blink.Stop();
            if (IsHandleCreated) Native.ExcludeFromCapture(Handle);
            Render();
        }

        string Digits()
        {
            int h = seconds / 3600;
            int m = (seconds % 3600) / 60;
            int s = seconds % 60;
            return h.ToString("00") + ":" + m.ToString("00") + ":" + s.ToString("00");
        }

        // ---------------- 绘制 ----------------

        void Render()
        {
            if (!IsHandleCreated) return;
            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;

            if (canvas == null || canvas.Width != w || canvas.Height != h)
            {
                if (canvas != null) canvas.Dispose();
                canvas = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            }

            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.Transparent);
                Theme.Smooth(g);

                float pad = Dpi.F(PAD);
                RectangleF panel = new RectangleF(pad, pad, w - pad * 2, h - pad * 2);
                float rad = Dpi.F(21);

                Theme.Shadow(g, panel, rad, 110, Dpi.F(7));

                Theme.Fill(g, panel, rad, Color.FromArgb(246, 20, 20, 24));
                Theme.Stroke(g, panel, rad, Color.FromArgb(hover ? 42 : 22, 255, 255, 255), Dpi.F(1));

                // 顶部一道极淡的玻璃高光
                using (System.Drawing.Drawing2D.LinearGradientBrush b = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new RectangleF(panel.X, panel.Y, panel.Width, panel.Height * 0.5f),
                    Color.FromArgb(16, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                using (System.Drawing.Drawing2D.GraphicsPath p = Theme.Round(
                    new RectangleF(panel.X + Dpi.F(1), panel.Y + Dpi.F(1), panel.Width - Dpi.F(2), panel.Height * 0.5f), rad))
                    g.FillPath(b, p);

                if (privacy)
                {
                    // 防窥态：一个只在本机可见的小胶囊，告诉你怎么退出
                    string big = "防窥中";
                    SizeF bs = g.MeasureString(big, Theme.fTitle, 400, StringFormat.GenericTypographic);
                    float moonW = Dpi.F(16);
                    float gap = Dpi.F(8);
                    float total = moonW + gap + bs.Width;
                    float bx = panel.X + (panel.Width - total) / 2f;
                    float cy = panel.Y + Dpi.F(29);

                    RectangleF mr = new RectangleF(bx, cy - Dpi.F(7.5f), Dpi.F(15), Dpi.F(15));
                    using (System.Drawing.Drawing2D.GraphicsPath mp = Theme.MoonPath(mr, 0.60f, -0.40f, 0.94f))
                    using (SolidBrush mb = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
                        g.FillPath(mb, mp);

                    Theme.Text(g, big, Theme.fTitle, Color.FromArgb(243, 255, 255, 255),
                        new RectangleF(bx + moonW + gap, cy - Dpi.F(17), bs.Width + Dpi.F(8), Dpi.F(34)),
                        StringAlignment.Near, StringAlignment.Center);

                    string sub = Blanker.ExitLabel.Length > 0 ? "点我退出 · " + Blanker.ExitLabel : "点我退出";
                    Theme.TextC(g, sub, Theme.fSmall,
                        Color.FromArgb(148, 255, 255, 255),
                        new RectangleF(panel.X + Dpi.F(6), panel.Y + Dpi.F(61), panel.Width - Dpi.F(12), Dpi.F(14)));
                }
                else
                {
                    RectangleF dr = new RectangleF(panel.X + Dpi.F(15), panel.Y + Dpi.F(12),
                                                   panel.Width - Dpi.F(30), Dpi.F(31));
                    Seg7.Draw(g, Digits(), dr, Theme.Red, colonOn);

                    string label = (mode == 0 ? "黑屏" : "关机") + " · 点击取消";
                    Theme.TextC(g, label, Theme.fSmall, Color.FromArgb(150, 255, 255, 255),
                        new RectangleF(panel.X, panel.Y + Dpi.F(61), panel.Width, Dpi.F(14)));
                }
            }

            Upload(canvas);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Render(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Render(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
            {
                Log.I("countdown window: click -> cancel");
                EventHandler h = CancelRequested;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Render(); }

        // ---------------- 分层窗口上传 ----------------

        void Upload(Bitmap bmp)
        {
            IntPtr screenDc = IntPtr.Zero, memDc = IntPtr.Zero, hBmp = IntPtr.Zero, oldBmp = IntPtr.Zero;
            try
            {
                screenDc = GetDC(IntPtr.Zero);
                memDc = CreateCompatibleDC(screenDc);
                hBmp = CreatePremultipliedDib(bmp, memDc);
                if (hBmp == IntPtr.Zero) return;
                oldBmp = SelectObject(memDc, hBmp);

                SIZE size = new SIZE();
                size.cx = bmp.Width; size.cy = bmp.Height;
                POINT src = new POINT();
                POINT dst = new POINT();
                dst.x = Left; dst.y = Top;

                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = 0;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = 1;   // AC_SRC_ALPHA

                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            }
            catch (Exception ex) { Log.I("ulw error " + ex.Message); }
            finally
            {
                if (oldBmp != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldBmp);
                if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
                if (memDc != IntPtr.Zero) DeleteDC(memDc);
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        static IntPtr CreatePremultipliedDib(Bitmap bmp, IntPtr hdc)
        {
            BITMAPINFO bi = new BITMAPINFO();
            bi.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bi.bmiHeader.biWidth = bmp.Width;
            bi.bmiHeader.biHeight = -bmp.Height;      // top-down
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = 0;

            IntPtr bits;
            IntPtr hBmp = CreateDIBSection(hdc, ref bi, 0, out bits, IntPtr.Zero, 0);
            if (hBmp == IntPtr.Zero || bits == IntPtr.Zero) return IntPtr.Zero;

            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                                         ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                unsafe
                {
                    byte* src = (byte*)bd.Scan0.ToPointer();
                    byte* dst = (byte*)bits.ToPointer();
                    int n = bmp.Width * bmp.Height;
                    for (int i = 0; i < n; i++)
                    {
                        byte a = src[i * 4 + 3];
                        if (a == 255)
                        {
                            dst[i * 4] = src[i * 4];
                            dst[i * 4 + 1] = src[i * 4 + 1];
                            dst[i * 4 + 2] = src[i * 4 + 2];
                        }
                        else
                        {
                            dst[i * 4] = (byte)(src[i * 4] * a / 255);
                            dst[i * 4 + 1] = (byte)(src[i * 4 + 1] * a / 255);
                            dst[i * 4 + 2] = (byte)(src[i * 4 + 2] * a / 255);
                        }
                        dst[i * 4 + 3] = a;
                    }
                }
            }
            finally { bmp.UnlockBits(bd); }
            return hBmp;
        }

        // ---------------- P/Invoke ----------------

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx; public int cy; }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int x; public int y; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize; public int biWidth; public int biHeight; public short biPlanes;
            public short biBitCount; public int biCompression; public int biSizeImage;
            public int biXPelsPerMeter; public int biYPelsPerMeter; public int biClrUsed; public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public int bmiColors;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage,
            out IntPtr ppvBits, IntPtr hSection, uint offset);
    }
}




