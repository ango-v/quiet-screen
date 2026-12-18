using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>v2 主壳：侧栏导航 + 卡片页面 + 双形态窗口。</summary>
    public sealed class ShellForm : Form
    {
        // ---------- 尺寸（设计像素） ----------
        public const float WCompact = 420, HCompact = 572;
        public const float WWide = 900, HWide = 620;
        public const float RailW = 64;

        internal Page[] Pages = new Page[5];
        public int Cur;
        public bool Expanded;
        public float NightAnim;

        /// <summary>展开进度 0..1。页面要跟着窗口一起长，别按布尔值一刀切。</summary>
        public float ExpandT { get { return expandT; } }

        // 展开/收起：一条 0→1 的连续进度同时驱动窗口尺寸、侧栏宽度和标题，
        // 三者同一帧一起走，才不会出现「窗子已经变宽、内容还是旧的」那种割裂。
        float expandT;
        float expandFrom, expandTo;
        DateTime expandStart;
        bool expandAnim;
        const float ExpandMs = 0.34f;
        int layoutW, layoutH;   // 本帧布局依据的客户区尺寸（动画中 ClientSize 会滞后一帧）
        int curX, curY;         // 动画期间的真实窗口位置（SetWindowPos 之后 WinForms 属性会滞后）

        // 布局结果
        public RectangleF Rail, Main, Head, View;
        RectangleF rBrand, rSide, rTheme, rMin, rClose;
        readonly RectangleF[] rNav = new RectangleF[5];

        // 交互
        Point lastPt;
        bool dragging;
        Point dragScreen;    // 按下时的鼠标屏幕坐标（不能用客户区坐标，见 OnMouseMove 注释）
        Point winStart;

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_NOREDRAW = 0x0008;
        const uint SWP_NOACTIVATE = 0x0010;
        const uint SWP_NOCOPYBITS = 0x0100;

        // 全局呼出热键：Ctrl + Shift + ~（VK_OEM_3）。RegisterHotKey 不需要管理员权限，
        // 只要组合没被别的程序占用就能注册成功；被占用时静默失败，不影响其它功能。
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        const int WM_HOTKEY = 0x0312;
        const int HK_ID = 0x5201;   // 不能撞 Blanker 的 0x5151~（退出防窥热键）
        const uint MOD_CTRL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
        const uint VK_OEM_3 = 0xC0;
        public bool HotKeyOk;
        float hoverSide, hoverTheme, hoverMin, hoverClose;
        float[] hoverNav = new float[5];
        bool pressedNav;

        Timer uiTimer, slowTimer, resizeTimer;
        bool resizing;
        DateTime lastSlow = DateTime.MinValue;
        float appear = 0f;
        int appearDir;

        NotifyIcon tray;

        // 截图自检
        public string ShotPath;
        public int ShotMode = -1;
        public int ShotTheme = -1;
        public bool ShotWide;
        public string ShotSkin;
        public int ShotSpeed;
        public int ShotScroll;
        public int ShotSizeW, ShotSizeH;

        public ShellForm()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Text = "静屏";
            BackColor = Skin.Page;
            KeyPreview = true;
            DoubleBuffered = true;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;

            AppState.Load();
            Color ca, cb;
            if (TryHex(AppState.CustomA, out ca) && TryHex(AppState.CustomB, out cb))
                Skin.SetCustom(ca, cb);
            Skin.SetSkin(AppState.Skin);
            Skin.SetNight(AppState.Night);
            NightAnim = Skin.Night;
            expandT = Expanded ? 1f : 0f;
            LoadBg();

            Pages[0] = new TimerPage();
            Pages[1] = new MonitorPage();
            Pages[2] = new ProcessPage();
            Pages[3] = new DevicePage();
            Pages[4] = new SettingsPage();
            for (int i = 0; i < Pages.Length; i++) Pages[i].Host = this;

            ClientSize = Expanded ? WideSize() : CompactSize();
            curX = Left; curY = Top;
            LayoutAll();
            PlaceOnTargetScreen();

            uiTimer = new Timer();
            uiTimer.Interval = 8;   // 60fps 上限：系统定时器有抖动，写 16 实际只跑到 ~36fps，写 8 才吃满
            uiTimer.Tick += UiTick;
            uiTimer.Start();

            slowTimer = new Timer();
            slowTimer.Interval = 1000;
            slowTimer.Tick += SlowTick;
            slowTimer.Start();

            Probe.ReadNetInfo();
            Probe.ReadHardwareAsync();

            // 预热：先采一次基准，200ms 后再采一次，首屏就有真实数值
            Probe.TickCpu(); Probe.TickMem();
            Timer warm = new Timer();
            warm.Interval = 220;
            warm.Tick += delegate
            {
                warm.Stop();
                warm.Dispose();
                try
                {
                    Probe.TickNet();
                    Probe.TickCpu();
                    Probe.TickMem();
                    Probe.TickDisk();
                    Probe.TickProcs();
                }
                catch { }
                Invalidate();
            };
            warm.Start();

            Blanker.Ended += BlankerEnded;
            BuildTray();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCorners();

            // 窗口图标必须自己给。任务栏取的不是 exe 里的资源，而是窗口图标（WM_GETICON），
            // 不给的话会沿用系统按 exe 缓存的那张旧图，改了 logo 任务栏也不会变。
            try
            {
                using (Bitmap b = IconFactory.Render(64))
                {
                    if (b != null)
                    {
                        IntPtr h = b.GetHicon();
                        // 先 Clone 出一份自有句柄，再把临时句柄还回去：FromHandle 不接管所有权，
                        // 直接 DestroyIcon 会让 Icon 之后取到已释放的句柄。
                        Icon ic = (Icon)Icon.FromHandle(h).Clone();
                        Icon = ic;
                        Native.DestroyIcon(h);
                    }
                }
            }
            catch { }

            try { HotKeyOk = RegisterHotKey(Handle, HK_ID, MOD_CTRL | MOD_SHIFT | MOD_NOREPEAT, VK_OEM_3); }
            catch { HotKeyOk = false; }
            Log.I("hotkey Ctrl+Shift+~ registered=" + HotKeyOk);
        }
        // ---------- 自定义背景 ----------
        Bitmap bgImg;

        public static bool TryHex(string s, out Color c)
        {
            c = Color.Empty;
            if (string.IsNullOrEmpty(s)) return false;
            string t = s.Trim().TrimStart('#');
            if (t.Length != 6) return false;
            try
            {
                int v = Convert.ToInt32(t, 16);
                c = Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
                return true;
            }
            catch { return false; }
        }

        public static string ToHex(Color c)
        {
            return c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        public void LoadBg()
        {
            if (bgImg != null) { bgImg.Dispose(); bgImg = null; }
            try
            {
                if (!string.IsNullOrEmpty(AppState.BgImage) && File.Exists(AppState.BgImage))
                {
                    using (Image im = Image.FromFile(AppState.BgImage))
                        bgImg = new Bitmap(im);
                }
            }
            catch (Exception ex) { Log.I("bg load: " + ex.Message); }
            DropBackdrop();
        }

        void ApplyCorners()
        {
            try
            {
                int pref = Native.DWMWCP_ROUND;
                int hr = Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
                if (hr != 0) throw new Exception("no dwm");
            }
            catch
            {
                try
                {
                    float rad = Dpi.F(22f - 4f * expandT);
                    using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, layoutW, layoutH), rad))
                    {
                        Region old = Region;
                        Region = new Region(p);
                        if (old != null) old.Dispose();   // 不释放会漏 GDI 句柄，拖动时更容易闪
                    }
                }
                catch { }
            }
        }

        /// <summary>优先用非主屏（用户把主屏让给全屏游戏），只有一块屏时退回主屏。</summary>
        public static Rectangle TargetWorkArea()
        {
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
                if (!all[i].Primary) return all[i].WorkingArea;
            return Screen.PrimaryScreen.WorkingArea;
        }

        void PlaceOnTargetScreen()
        {
            Rectangle wa = TargetWorkArea();
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
            Log.I("place " + Location.X + "," + Location.Y + " on wa "
                  + wa.X + "," + wa.Y + " " + wa.Width + "x" + wa.Height);
        }

        protected override bool ShowWithoutActivation
        {
            // 截图模式不抢前台焦点，避免打断正在做的事（比如全屏游戏）
            get { return ShotPath != null; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            appearDir = 1;
            if (ShotPath != null)
            {
                if (ShotWide) SetExpanded(true);
                if (ShotSizeW > 0 && ShotSizeH > 0)
                    ClientSize = new Size(Dpi.I(ShotSizeW), Dpi.I(ShotSizeH));
                if (ShotMode >= 0) { AppState.Mode = ShotMode; }
                if (ShotTheme >= 0) { Skin.SetNight(ShotTheme == 1); NightAnim = Skin.Night; }
                if (!string.IsNullOrEmpty(ShotSkin)) Skin.SetSkin(ShotSkin);
                if (ShotPath.IndexOf("process") >= 0) Cur = 2;
                else if (ShotPath.IndexOf("device") >= 0) Cur = 3;
                else if (ShotPath.IndexOf("settings") >= 0) Cur = 4;
                else if (ShotPath.IndexOf("monitor") >= 0) Cur = 1;
                if (ShotSpeed > 0) Probe.StartSpeedTest();
                LayoutAll();
                appear = 1f;   // 截图不跑入场蒙层，避免截到半透明画面
                if (ShotScroll > 0) { Pages[Cur].Scroll = ShotScroll; }
                Timer shot = new Timer();
                shot.Interval = ShotSpeed == 2 ? 6800 : (ShotSpeed > 0 ? 15000 : 1400);
                shot.Tick += delegate
                {
                    shot.Stop();
                    try
                    {
                        // 先空跑一帧把 ScrollMax 算出来，再按它设滚动位置，最后抓图
                        Pages[Cur].Scroll = 0;
                        Invalidate();
                        Update();
                        float maxScroll = Pages[Cur].ScrollMax;
                        Pages[Cur].Scroll = ShotScroll >= 9000 ? maxScroll
                                        : Math.Min(ShotScroll, maxScroll);
                        Invalidate();
                        Update();
                        // 文件名带 selall 时，顺带把整页文字抓出来核对一遍
                        if (ShotPath.IndexOf("selall") >= 0)
                        {
                            Log.I("alltext spans=" + TextSelect.Count
                                + " text=[" + TextSelect.GetPageText().Replace("\r\n", " ⏎ ") + "]");
                        }
                        using (Bitmap bmp = new Bitmap(Width, Height))
                        {
                            DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                            bmp.Save(ShotPath, System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    catch (Exception ex) { Log.I("shot: " + ex.Message); }
                    Close();
                };
                shot.Start();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 关闭即退出：不再躲进托盘。热键、托盘图标、倒计时一起收干净，不留后台残渣。
            AppState.Save();
            try { if (Pages[0] is TimerPage) ((TimerPage)Pages[0]).CancelCountdown(false); }
            catch { }
            try { if (HotKeyOk) { UnregisterHotKey(Handle, HK_ID); HotKeyOk = false; } }
            catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } }
            catch { }
            try { Blanker.Stop(); } catch { }
            base.OnFormClosing(e);
        }

        void BuildTray()
        {
            try
            {
                tray = new NotifyIcon();
                tray.Icon = IconFactory.Render(32) != null ? Icon.FromHandle(IconFactory.Render(32).GetHicon()) : SystemIcons.Application;
                tray.Text = "静屏 · 定时黑屏 / 定时关机";
                tray.Visible = false;
                ContextMenuStrip m = new ContextMenuStrip();
                m.Items.Add("打开静屏", null, delegate { ShowUp(); });
                m.Items.Add("开始 / 取消 倒计时", null, delegate
                {
                    ShowUp();
                    TimerPage t = Pages[0] as TimerPage;
                    if (t != null) t.ToggleRun();
                });
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("取消计划关机", null, delegate
                {
                    try
                    {
                        Process p = new Process();
                        p.StartInfo.FileName = "shutdown.exe";
                        p.StartInfo.Arguments = "/a";
                        p.StartInfo.UseShellExecute = false;
                        p.StartInfo.CreateNoWindow = true;
                        p.Start();
                        shutdownPending = false;
                    }
                    catch { }
                });
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("退出", null, delegate
                {
                    Close();
                });
                tray.ContextMenuStrip = m;
                tray.DoubleClick += delegate { ShowUp(); };
            }
            catch (Exception ex) { Log.I("tray: " + ex.Message); }
        }

        /// <summary>最小化进任务栏（不是藏起来）：任务栏上照旧有按钮，点一下回来。</summary>
        public void MinimizeToTaskbar()
        {
            if (tray != null) tray.Visible = false;
            WindowState = FormWindowState.Minimized;
        }

        public void ShowUp()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            // 热键从后台唤起时系统不一定给前台，用一次 TopMost 翻转把窗口提上来
            try { TopMost = true; TopMost = false; } catch { }
            Activate();
            if (tray != null) tray.Visible = false;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // 最小化时窗口尺寸会塌成 0，此时重排会算出负宽度，直接跳过；还原时还会再触发一次
            if (WindowState == FormWindowState.Minimized) return;
            if (ClientSize.Width < 120 || ClientSize.Height < 120) return;
            // 展开动画期间不走这里：系统这条路径拿到的 ClientSize 可能还是上一帧的值，
            // 会把 UiTick 刚排好的布局盖回去，表现就是内容比窗口大一圈。
            if (expandAnim) return;
            LayoutAll();
            // 拖边框的过程中不重建背景位图（一次要画渐变 + 两枚光晕，会掉帧），
            // 先拿旧背景拉伸顶上，停手 160ms 后再按新尺寸重建一次。
            resizing = true;
            if (resizeTimer == null)
            {
                resizeTimer = new Timer();
                resizeTimer.Interval = 160;
                resizeTimer.Tick += delegate
                {
                    resizeTimer.Stop();
                    resizing = false;
                    DropBackdrop();
                    if (!Expanded) SaveCompactSize();
                    Invalidate();
                };
            }
            resizeTimer.Stop();
            resizeTimer.Start();
            Invalidate();
        }

        // ================= 布局 =================
        /// <summary>紧凑形态尺寸：优先用用户上次拖出来的大小，没拖过就用预设。</summary>
        Size CompactSize()
        {
            int w = AppState.WinW >= 340 ? AppState.WinW : (int)WCompact;
            int h = AppState.WinH >= 420 ? AppState.WinH : (int)HCompact;
            return new Size(Dpi.I(w), Dpi.I(h));
        }

        Size WideSize() { return new Size(Dpi.I(WWide), Dpi.I(HWide)); }

        void SaveCompactSize()
        {
            if (ShotPath != null) return;
            int w = (int)Math.Round(ClientSize.Width / Dpi.S);
            int h = (int)Math.Round(ClientSize.Height / Dpi.S);
            if (w < 340 || h < 420) return;
            if (AppState.WinW == w && AppState.WinH == h) return;
            AppState.WinW = w;
            AppState.WinH = h;
            AppState.Save();
        }

        public void LayoutAll()
        {
            LayoutAll(ClientSize.Width, ClientSize.Height);
        }

        /// <summary>
        /// 显式尺寸版：动画帧里刚 set 完 ClientSize，读回来可能还是上一帧的值，
        /// 内容会比窗口大一圈（右侧被裁）。所以直接把这一帧的目标尺寸喂进来。
        /// </summary>
        void LayoutAll(int cw, int ch, bool onlyCurrent = false)
        {
            layoutW = cw; layoutH = ch;
            float w = cw, h = ch;
            Rail = new RectangleF(0, 0, Dpi.F(RailW) * expandT, h);
            Main = new RectangleF(Rail.Right, 0, w - Rail.Right, h);

            float padX = Dpi.F(16f + 4f * expandT);
            float headY = Dpi.F(14f + 2f * expandT);
            float headH = Dpi.F(Expanded ? 26 : 26);

            Head = new RectangleF(Main.X + padX, headY, Main.Width - padX * 2, headH);
            View = new RectangleF(Main.X + padX, Head.Bottom + Dpi.F(12),
                                  Main.Width - padX * 2, h - (Head.Bottom + Dpi.F(12)) - Dpi.F(14));

            rBrand = new RectangleF(Dpi.F(16), Dpi.F(14), Dpi.F(32), Dpi.F(32));
            rSide = new RectangleF(Head.X, Head.Y, Dpi.F(26), Dpi.F(26));

            float bw = Dpi.F(26);
            rClose = new RectangleF(Head.Right - bw, Head.Y + Dpi.F(1), bw, bw);
            rMin = new RectangleF(rClose.X - Dpi.F(6) - bw, Head.Y + Dpi.F(1), bw, bw);
            rTheme = new RectangleF(rMin.X - Dpi.F(6) - bw, Head.Y + Dpi.F(1), bw, bw);

            float navY = Dpi.F(64) + Dpi.F(12);
            for (int i = 0; i < 5; i++)
            {
                rNav[i] = new RectangleF(Dpi.F(12), navY + i * Dpi.F(48), Dpi.F(40), Dpi.F(40));
            }

            if (onlyCurrent) Pages[Cur].Layout();
            else for (int i = 0; i < Pages.Length; i++) Pages[i].Layout();
            ApplyCorners();
        }

        public void SetExpanded(bool on)
        {
            if (Expanded == on) return;
            Expanded = on;
            curX = Left; curY = Top;   // 非动画状态下 WinForms 的值才可信，先校准一次

            if (ShotPath != null)
            {
                // 截图要的是稳定的一帧，不跑动画
                expandAnim = false;
                expandT = on ? 1f : 0f;
                ApplyExpandRect(expandT, true);
                Invalidate();
                return;
            }

            expandFrom = expandT;
            expandTo = on ? 1f : 0f;
            expandStart = DateTime.Now;
            expandAnim = true;
            // 动画期间把节拍器压到 1ms：WM_TIMER 会自动合并，于是「队列里一有就画」，
            // 帧间隔就等于单帧耗时本身（8ms 上下），不再被 8/16ms 的定时器量化成忽快忽慢。
            if (uiTimer != null) uiTimer.Interval = 1;
            Theme.FastPaint = true;

        }

        /// <summary>先慢、中段加速、柔收尾：iOS 抽屉/弹层的标准观感，比纯减速更「不冲」。</summary>
        static float EaseInOutCubic(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            if (t < 0.5f) return 4f * t * t * t;
            float u = -2f * t + 2f;
            return 1f - u * u * u / 2f;
        }

        /// <summary>
        /// 按进度把窗口放到紧凑与宽版之间，中心点钉住不动。
        /// 位置和尺寸必须一次 SetWindowPos 改完：分两次（先 ClientSize 再 Location）
        /// DWM 在同一帧里会看到两个中间态，肉眼就是「抖」。所以这里不走 WinForms 的
        /// ClientSize/Location 属性，自己记 curX/curY + layoutW/layoutH。
        /// </summary>
        void ApplyExpandRect(float t, bool full)
        {
            Size cs = CompactSize(), ws = WideSize();
            int w = (int)Math.Round(cs.Width + (ws.Width - cs.Width) * t);
            int h = (int)Math.Round(cs.Height + (ws.Height - cs.Height) * t);
            int cx = curX + layoutW / 2, cy = curY + layoutH / 2;

            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int m = Dpi.I(8);
            int l = cx - w / 2, tp = cy - h / 2;
            if (l < wa.Left + m) l = wa.Left + m;
            if (tp < wa.Top + m) tp = wa.Top + m;
            if (l + w > wa.Right - m) l = wa.Right - m - w;
            if (tp + h > wa.Bottom - m) tp = wa.Bottom - m - h;

            SetWindowPos(Handle, IntPtr.Zero, l, tp, w, h,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOCOPYBITS | SWP_NOREDRAW);
            curX = l; curY = tp;

            // 动画帧只排当前页：五页一起排每帧多花几毫秒，掉帧就是这么来的
            LayoutAll(w, h, !full);
        }

        public void Go(int i)
        {
            if (i < 0 || i >= Pages.Length) return;
            if (!Expanded && i != 0) return;
            Cur = i;
            Pages[Cur].OnShow();
            Invalidate();
        }

        /// <summary>跳到进程页并按指定维度排：0 全部 / 1 CPU / 2 内存 / 3 磁盘。</summary>
        public void GoProcess(int filter)
        {
            if (!Expanded) SetExpanded(true);
            ProcessPage p = Pages[2] as ProcessPage;
            if (p != null) p.SetFilter(filter);
            Go(2);
        }

        /// <summary>自检：点亮监控页某张卡的悬停态。</summary>
        public void SelfTestHover(int i)
        {
            MonitorPage m = Pages[1] as MonitorPage;
            if (m != null) m.SelfTestHover(i);
        }

        /// <summary>自检：直接走一遍"设定时间 → 开始倒计时"。</summary>
        public void SelfTestCountdown(int seconds)
        {
            TimerPage t = Pages[0] as TimerPage;
            if (t != null) t.StartWith(seconds);
        }

        /// <summary>拖动压测用：每帧让秒列滚一格，模拟拖动时的持续重绘。</summary>
        public bool SpinMode;

        public void SelfTestSpin()
        {
            TimerPage t = Pages[0] as TimerPage;
            if (t != null) t.SelfTestSpin();
        }

        // ================= 定时驱动 =================
        void UiTick(object s, EventArgs e)
        {
            bool anim = false;
            float target = Skin.Night;
            if (Math.Abs(NightAnim - target) > 0.004f)
            {
                NightAnim += (target - NightAnim) * 0.22f;
                anim = true;
            }
            else if (NightAnim != target) { NightAnim = target; anim = true; }

            bool paintedNow = false;
            if (expandAnim)
            {
                float et = (float)(DateTime.Now - expandStart).TotalSeconds / ExpandMs;
                if (et >= 1f) { et = 1f; expandAnim = false; }
                expandT = expandFrom + (expandTo - expandFrom) * EaseInOutCubic(et);
                ApplyExpandRect(expandT, !expandAnim);
                // 收到一半以下再切回第一页：宽版页面的五列布局塞进窄窗会挤成一团
                if (!Expanded && Cur != 0 && expandT < 0.55f) Go(0);
                if (!expandAnim)
                {
                    // 动画结束后把背景缓存清掉：之后的尺寸只可能稳定在两态之一，重建一次就够
                    resizing = false;
                    DropBackdrop();
                    if (!Expanded) SaveCompactSize();
                    if (resizeTimer != null) resizeTimer.Stop();
                    if (uiTimer != null) uiTimer.Interval = 8;
                    Theme.FastPaint = false;

                    Invalidate();
                }
                else
                {
                    // 同步画完这一帧，再交给 DwmFlush 对齐屏幕刷新：两者配合才能既不错帧也不抖。
                    Invalidate();
                    Update();
                    paintedNow = true;
                }
                anim = true;
            }

            if (appearDir > 0 && appear < 1f) { appear = Math.Min(1f, appear + 0.09f); anim = true; }

            Pages[Cur].OnTick();
            if (SpinMode) SelfTestSpin();

            // 静止页面不再逐帧空转：只有动画中、或当前页确实在动时才重画。
            if (!paintedNow && (anim || Pages[Cur].Busy)) Invalidate();

            // 对齐屏幕刷新：不这么做的话帧间隔跟 60Hz 对不上，合成器会周期性地丢一帧或重复一帧，
            // 看上去就是「抖」。DwmFlush 会阻塞到下一次合成，帧率自动锁到刷新率。
            if (expandAnim) { try { Native.DwmFlush(); } catch { } }
        }

        void SlowTick(object s, EventArgs e)
        {
            // 动画期间不跑后台探测：枚举进程/读 WMI 动辄几十毫秒，正好卡在动画中间就是一次掉帧。
            // 迟一轮再补，界面上看不出来。
            if (expandAnim) return;
            try
            {
                Probe.TickNet();
                Probe.TickCpu();
                Probe.TickMem();
                Probe.TickDisk();
                if (Cur == 1 || Cur == 2) Probe.TickProcs();
                if ((DateTime.Now - lastSlow).TotalSeconds > 3)
                {
                    lastSlow = DateTime.Now;
                    Probe.ReadNetInfo();
                }
                AutoShutdownTick();
            }
            catch (Exception ex) { Log.I("probe: " + ex.Message); }
        }

        // ---------- 传完自动关机 ----------
        bool transferSeen;
        int idleSeconds;

        void AutoShutdownTick()
        {
            if (!AppState.AutoOffOnTransfer)
            {
                transferSeen = false;
                idleSeconds = 0;
                return;
            }
            if (shutdownPending) return;

            bool busy = Probe.DownBps > 1048576 || Probe.DiskWriteBps > 2097152;
            if (busy)
            {
                transferSeen = true;
                idleSeconds = 0;
                return;
            }
            if (!transferSeen) return;

            bool quiet = Probe.DownBps < 131072 && Probe.DiskWriteBps < 1.0 * 1048576;
            if (!quiet) { idleSeconds = 0; return; }

            idleSeconds++;
            if (idleSeconds >= 300 && !Program.DryRun)
            {
                shutdownPending = true;
                try
                {
                    Process p = new Process();
                    p.StartInfo.FileName = "shutdown.exe";
                    p.StartInfo.Arguments = "/s /t 60 /c \"静屏：传输已完成，60 秒后关机（shutdown /a 可取消）\"";
                    p.StartInfo.UseShellExecute = false;
                    p.StartInfo.CreateNoWindow = true;
                    p.Start();
                    Log.I("auto shutdown: transfer finished, idle 5min");
                    if (tray != null)
                    {
                        try
                        {
                            tray.BalloonTipTitle = "静屏";
                            tray.BalloonTipText = "传输已结束，60 秒后关机。托盘菜单可取消。";
                            tray.ShowBalloonTip(5000);
                        }
                        catch { }
                    }
                }
                catch (Exception ex) { Log.I("auto shutdown failed: " + ex.Message); }
            }
        }

        bool shutdownPending;

        void BlankerEnded(object s, EventArgs e)
        {
            Invalidate();
        }

        // ================= 绘制 =================
        // 自绘窗口：不让系统擦背景，否则拖动/滚动时会先闪一下底色
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0014) { m.Result = (IntPtr)1; return; }   // WM_ERASEBKGND

            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HK_ID)   // Ctrl + Shift + ~ 呼出
            {
                ShowUp();
                return;
            }

            // 无边框窗口自己接管缩放：靠边 5px / 四角 9px 交给系统做 resize，
            // 系统会顺手给 sizewe / sizenwse 光标，比自己写一套靠谱。
            if (m.Msg == 0x0084)   // WM_NCHITTEST
            {
                base.WndProc(ref m);
                if (m.Result.ToInt32() == 1)   // HTCLIENT：只在客户区内部判断，非客户区不动
                {
                    int lp = unchecked((int)(long)m.LParam);
                    Point cp = PointToClient(new Point(
                        unchecked((short)(lp & 0xFFFF)), unchecked((short)((lp >> 16) & 0xFFFF))));
                    int w = ClientSize.Width, h = ClientSize.Height;
                    int edge = Math.Max(3, Dpi.I(5));
                    int corner = Math.Max(6, Dpi.I(9));
                    bool l = cp.X < corner, r = cp.X >= w - corner;
                    bool t = cp.Y < corner, b = cp.Y >= h - corner;
                    if (t && l) m.Result = (IntPtr)13;        // HTTOPLEFT
                    else if (t && r) m.Result = (IntPtr)14;   // HTTOPRIGHT
                    else if (b && l) m.Result = (IntPtr)16;   // HTBOTTOMLEFT
                    else if (b && r) m.Result = (IntPtr)17;   // HTBOTTOMRIGHT
                    else if (cp.X < edge) m.Result = (IntPtr)10;      // HTLEFT
                    else if (cp.X >= w - edge) m.Result = (IntPtr)11; // HTRIGHT
                    else if (cp.Y < edge) m.Result = (IntPtr)12;      // HTTOP
                    else if (cp.Y >= h - edge) m.Result = (IntPtr)15; // HTBOTTOM
                }
                return;
            }

            if (m.Msg == 0x0024)   // WM_GETMINMAXINFO：挡住拖太小
            {
                base.WndProc(ref m);
                MinMaxInfo mmi = (MinMaxInfo)Marshal.PtrToStructure(m.LParam, typeof(MinMaxInfo));
                mmi.minTrack.X = Dpi.I(Expanded ? 620 : 340);
                mmi.minTrack.Y = Dpi.I(Expanded ? 480 : 420);
                Marshal.StructureToPtr(mmi, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PtL { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct MinMaxInfo
        {
            public PtL reserved, maxSize, maxPos, minTrack, maxTrack;
        }

        // 背景（主题渐变 + 两枚 PathGradientBrush 光晕 + 背景图缩放）只在尺寸 / 主题 / 夜间 /
        // 自定义色 / 背景图变化时重建一次，其余每帧直接贴位图。这两枚光晕比整页卡片加起来还贵。
        Bitmap bgFlat;
        string bgFlatKey;

        public void DropBackdrop()
        {
            bgFlatKey = null;
            if (bgFlat != null) { bgFlat.Dispose(); bgFlat = null; }
        }

        Bitmap Backdrop()
        {
            string key = ClientSize.Width + "x" + ClientSize.Height
                       + "|" + AppState.Skin + "|" + Skin.Night.ToString("0.00")
                       + "|" + AppState.CustomA + AppState.CustomB
                       + "|" + (bgImg == null ? "-" : bgImg.Width + "x" + bgImg.Height + "@" + bgImg.GetHashCode());
            if (bgFlat != null && bgFlatKey == key) return bgFlat;
            DropBackdrop();
            Bitmap bmp = new Bitmap(ClientSize.Width, ClientSize.Height,
                                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics gg = Graphics.FromImage(bmp))
            {
                Theme.Smooth(gg);
                PaintBackdrop(gg, new RectangleF(0, 0, bmp.Width, bmp.Height));
            }
            bgFlat = bmp;
            bgFlatKey = key;
            return bmp;
        }

        // 动画用的整张宽版背板（有背景图时）。尺寸固定，动画帧只做整数贴图。
        Bitmap bgWide;
        string bgWideKey;

        Bitmap WideBackdrop()
        {
            Size ws = WideSize();
            string key = AppState.Skin + "|" + Skin.Night.ToString("0.00")
                       + "|" + AppState.CustomA + AppState.CustomB
                       + "|" + (bgImg == null ? "-" : bgImg.Width + "x" + bgImg.Height + "@" + bgImg.GetHashCode());
            if (bgWide != null && bgWideKey == key) return bgWide;
            if (bgWide != null) { bgWide.Dispose(); bgWide = null; }
            Bitmap bmp = new Bitmap(ws.Width, ws.Height,
                                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics gg = Graphics.FromImage(bmp))
            {
                Theme.Smooth(gg);
                PaintBackdrop(gg, new RectangleF(0, 0, ws.Width, ws.Height));
            }
            bgWide = bmp; bgWideKey = key;
            return bmp;
        }

        void PaintBackdrop(Graphics g, RectangleF full)
        {
            // 窗口底：主题渐变 + 两枚光晕
            if (bgImg != null)
            {
                try
                {
                    float sc = Math.Max(full.Width / bgImg.Width, full.Height / bgImg.Height);
                    float dw = bgImg.Width * sc, dh = bgImg.Height * sc;
                    RectangleF dst = new RectangleF((full.Width - dw) / 2f, (full.Height - dh) / 2f, dw, dh);
                    using (System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes())
                    {
                        System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix();
                        float k = Skin.Night > .3f ? 0.42f : 0.58f;
                        cm.Matrix33 = k;
                        ia.SetColorMatrix(cm);
                        g.DrawImage(bgImg, Rectangle.Round(dst), 0, 0, bgImg.Width, bgImg.Height,
                                    GraphicsUnit.Pixel, ia);
                    }
                    using (SolidBrush ov = new SolidBrush(Color.FromArgb(Skin.Night > .5f ? 150 : 120, Skin.Bg1)))
                        g.FillRectangle(ov, full);
                }
                catch { }
            }

            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(0, 0, Math.Max(full.Width, 2), Math.Max(full.Height, 2)),
                bgImg != null ? Theme.Alpha(Skin.Bg1, 210) : Skin.Bg1,
                bgImg != null ? Theme.Alpha(Skin.Bg2, 235) : Skin.Bg2, 158f))
                g.FillRectangle(b, full);

            DrawGlows(g, full.Width, full.Height);
        }

        void DrawGlows(Graphics g, float w, float h)
        {
            Theme.GlowFast(g, new RectangleF(-Dpi.F(150), -Dpi.F(170), Dpi.F(420), Dpi.F(420)),
                       Skin.P1, Skin.Night > .5f ? 34 : 40);
            Theme.GlowFast(g, new RectangleF(w - Dpi.F(260), h - Dpi.F(230),
                       Dpi.F(400), Dpi.F(400)), Skin.P2, Skin.Night > .5f ? 26 : 30);
        }

        // 纯渐变底按宽版尺寸渲染一次，之后所有尺寸都从这里居中裁。
        Bitmap bgGrad;
        string bgGradKey;

        Bitmap GradWide()
        {
            Size ws = WideSize();
            string key = AppState.Skin + "|" + Skin.Night.ToString("0.00")
                       + "|" + AppState.CustomA + AppState.CustomB;
            if (bgGrad != null && bgGradKey == key) return bgGrad;
            if (bgGrad != null) { bgGrad.Dispose(); bgGrad = null; }
            Bitmap bmp = new Bitmap(ws.Width, ws.Height,
                                    System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics gg = Graphics.FromImage(bmp))
            {
                Theme.Smooth(gg);
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new RectangleF(0, 0, bmp.Width, bmp.Height), Skin.Bg1, Skin.Bg2, 158f))
                    gg.FillRectangle(b, 0, 0, bmp.Width, bmp.Height);
            }
            bgGrad = bmp; bgGradKey = key;
            return bmp;
        }

        // ---- 帧耗时统计（仅 --perf 时生效，每 120 帧写一行日志）----
        int perfFrames;
        double perfSum, perfMax;

        void PerfFrame(double ms)
        {
            perfFrames++;
            perfSum += ms;
            if (ms > perfMax) perfMax = ms;
            if (perfFrames >= 120)
            {
                Log.I("frame avg=" + (perfSum / perfFrames).ToString("0.0")
                      + "ms max=" + perfMax.ToString("0.0") + "ms");
                perfFrames = 0; perfSum = 0; perfMax = 0;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Smooth(g);
            TextSelect.FrameBegin();   // 本帧的可选文本从零开始登记

            RectangleF full = new RectangleF(0, 0, layoutW, layoutH);

            System.Diagnostics.Stopwatch sw = Program.PerfLog
                ? System.Diagnostics.Stopwatch.StartNew() : null;

            if (bgImg != null)
            {
                if (resizing)
                {
                    // 有背景图时动画帧不做缩放：整张背板提前按宽版尺寸画好，居中裁一块贴上去。
                    // 每帧把照片拉一次要 5ms 上下，是掉帧最大的一笔。窗口当取景框，图不动。
                    Bitmap wb = WideBackdrop();
                    g.DrawImageUnscaled(wb, (layoutW - wb.Width) / 2, (layoutH - wb.Height) / 2);
                }
                else
                    g.DrawImageUnscaled(Backdrop(), 0, 0);
            }
            else
            {
                // 纯渐变底：按宽版尺寸画好一张，按窗口居中裁切贴上，光晕另外按窗口四个角贴。
                // 渐变本来就平滑，裁和缩放看不出差别，但省掉了每帧重填一遍渐变。
                Bitmap gd = GradWide();
                g.DrawImageUnscaled(gd, (layoutW - gd.Width) / 2, (layoutH - gd.Height) / 2);
                DrawGlows(g, layoutW, layoutH);
            }

            if (Rail.Width > Dpi.F(3)) DrawRail(g);

            DrawHead(g);

            // 页面
            GraphicsState st = g.Save();
            g.SetClip(View);
            Pages[Cur].Draw(g, View);
            g.Restore(st);

            // 选区高亮已去掉：拖选改成了双击整条复制（见 OnMouseDoubleClick）

            if (appear < 1f)
            {
                int a = (int)((1f - appear) * 255);
                if (a > 0)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(a, Skin.Bg1)))
                        g.FillRectangle(b, full);
                }
            }

            DrawToast(g);

            if (sw != null) { sw.Stop(); PerfFrame(sw.Elapsed.TotalMilliseconds); }
        }

        void DrawRail(Graphics g)
        {
            // 展开途中侧栏是窄带：内容按最终位置画、用侧栏矩形裁，
            // 看起来就是整块面板从左边推出来，而不是图标一个个跳。
            GraphicsState rs = g.Save();
            g.SetClip(Rail);
            Theme.Fill(g, Rail, 0, Skin.Rail);
            using (Pen p = new Pen(Skin.Hair, 1f))
                g.DrawLine(p, Rail.Right - 0.5f, 0, Rail.Right - 0.5f, Rail.Height);

            // 品牌方块：固定紫（品牌识别，不跟皮肤），和 exe 图标同一套画法
            RectangleF brand = rBrand;
            IconFactory.DrawPlate(g, brand);
            IconFactory.DrawGlyph(g, brand, Color.FromArgb(253, 252, 248), Color.FromArgb(232, 227, 250));

            for (int i = 0; i < 5; i++)
            {
                RectangleF r = rNav[i];
                bool on = i == Cur;
                float hv = hoverNav[i];
                if (on)
                    Theme.Fill(g, r, Dpi.F(12), Skin.Sel);
                else if (hv > 0.01f)
                    Theme.Fill(g, r, Dpi.F(12), Color.FromArgb((int)(hv * (Skin.Night > .5f ? 26 : 16)), Skin.Ink));

                Color c = on ? Skin.P1 : Color.FromArgb((int)(255 * (0.62f + hv * 0.38f)), Skin.Ink2);
                RectangleF ir = new RectangleF(r.X + Dpi.F(10.5f), r.Y + Dpi.F(10.5f), Dpi.F(19), Dpi.F(19));
                Ico.Draw(g, NavIcon(i), ir, c, Dpi.F(1.7f));
            }

            // 版本号：压在侧栏最底下，浅到不抢视线，但一眼能找到。
            // 只读 AppState.Version，别在这里写死字符串。
            RectangleF vr = new RectangleF(0, Rail.Bottom - Dpi.F(26), Rail.Width, Dpi.F(14));
            Skin.TextC(g, "v" + AppState.Version, Skin.F(8.5f),
                Skin.Night > .5f ? Color.FromArgb(112, 118, 136) : Color.FromArgb(146, 151, 168), vr);
            g.Restore(rs);
        }

        public static string NavIcon(int i)
        {
            switch (i)
            {
                case 0: return "timer";
                case 1: return "monitor";
                case 2: return "process";
                case 3: return "device";
                default: return "settings";
            }
        }

        void DrawHead(Graphics g)
        {
            // 侧栏折叠按钮
            float hs = hoverSide;
            if (hs > 0.01f)
                Theme.Fill(g, rSide, Dpi.F(8), Color.FromArgb((int)(hs * (Skin.Night > .5f ? 26 : 16)), Skin.Ink));
            Ico.Draw(g, "collapse", new RectangleF(rSide.X + Dpi.F(4.5f), rSide.Y + Dpi.F(4.5f), Dpi.F(17), Dpi.F(17)),
                     Color.FromArgb((int)(255 * (0.6f + hs * 0.4f)), Skin.Ink2), Dpi.F(1.6f));

            // 标题：紧凑态是产品名，宽版是页名。两段错开淡、中间留一小段空档，
            // 直接交叉会两个字重影；字号全程不变，免得缩放中字体跳。
            RectangleF tr = new RectangleF(rSide.Right + Dpi.F(10), Head.Y, Dpi.F(320), Head.Height);
            float aProduct = expandT <= 0.32f ? 1f : Math.Max(0f, 1f - (expandT - 0.32f) / 0.24f);
            float aPage = expandT <= 0.62f ? 0f : Math.Min(1f, (expandT - 0.62f) / 0.38f);
            if (aProduct > 0.01f)
                Skin.TextL(g, "静屏", Skin.FB(16f), Color.FromArgb((int)(255 * aProduct), Skin.Ink), tr);
            if (aPage > 0.01f)
                Skin.TextL(g, Pages[Cur].Title, Skin.FB(16f), Color.FromArgb((int)(255 * aPage), Skin.Ink), tr);

            // 右侧三键
            HeadBtn(g, rTheme, Skin.Night > .5f ? "moon" : "sun", hoverTheme);
            HeadBtn(g, rMin, "min", hoverMin);
            HeadBtn(g, rClose, "close", hoverClose);
        }

        void HeadBtn(Graphics g, RectangleF r, string icon, float hv)
        {
            if (hv > 0.01f)
                Theme.Fill(g, r, Dpi.F(8), Color.FromArgb((int)(hv * (Skin.Night > .5f ? 28 : 16)), Skin.Ink));
            Ico.Draw(g, icon, new RectangleF(r.X + Dpi.F(5f), r.Y + Dpi.F(5f), Dpi.F(16), Dpi.F(16)),
                     Color.FromArgb((int)(255 * (0.62f + hv * 0.38f)), Skin.Ink2), Dpi.F(1.6f));
        }

        // ================= 交互 =================
        /// <summary>
        /// 页面命中用的坐标。各页的命中矩形是在 Draw 里按「窗口坐标」建的（已经减去过 Scroll），
        /// 所以这里必须原样传窗口坐标；以前加了 Scroll 进去，滚过多少就点偏多少，
        /// 表现就是按钮/设备行「点了没反应」。
        /// </summary>
        PointF ContentPoint(Point p) { return new PointF(p.X, p.Y); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            PointF p = ContentPoint(e.Location);
            lastPt = e.Location;

            if (e.Button != MouseButtons.Left) return;

            if (rSide.Contains(e.Location)) { SetExpanded(!Expanded); return; }
            if (rTheme.Contains(e.Location)) { ToggleNight(); return; }
            if (rMin.Contains(e.Location)) { MinimizeToTaskbar(); return; }
            if (rClose.Contains(e.Location)) { Close(); return; }

            if (Expanded)
            {
                for (int i = 0; i < 5; i++)
                    if (rNav[i].Contains(e.Location)) { pressedNav = true; Go(i); return; }
            }

            if (View.Contains(e.Location))
            {
                Pages[Cur].OnDown(p);
                return;
            }

            if (Head.Contains(e.Location))
            {
                dragging = true;
                dragScreen = Cursor.Position;
                winStart = Location;
                uiTimer.Stop();   // 拖动期间不刷新，否则系统搬图与自身重绘互相打架
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                // 位移一律用「屏幕坐标差」算。以前用 e.X/e.Y（客户区坐标），窗口一移动，
                // 客户区原点也跟着移动，下一次算出来的位移就把上一次的位移又抵消掉，
                // 于是窗口在跟手位置和原位置之间来回跳，看起来就是持续闪烁。
                Point now = Cursor.Position;
                SetWindowPos(Handle, IntPtr.Zero,
                    winStart.X + (now.X - dragScreen.X),
                    winStart.Y + (now.Y - dragScreen.Y),
                    0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOREDRAW);
                return;
            }
            Hover(e.Location);

            // Capture 打开时（比如正在拖亮度滑块）即使鼠标越出可视区也要继续转发，
            // 否则拖到边上滑块就卡住不动了。
            bool inView = View.Contains(e.Location);
            if (inView || Capture)
                Pages[Cur].OnMove(ContentPoint(e.Location));
            Cursor = (inView && Pages[Cur].HandAt(ContentPoint(e.Location)))
                ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button == MouseButtons.Right)
            {
                if (View.Contains(e.Location)) ShowMenu(ContentPoint(e.Location));
                return;
            }

            bool wasDrag = dragging;
            dragging = false;
            pressedNav = false;
            if (View.Contains(e.Location) || Capture) Pages[Cur].OnUp(ContentPoint(e.Location));
            if (wasDrag)
            {
                // 拖动结束补一次完整重绘，并恢复定时刷新
                Invalidate();
                Update();
                uiTimer.Start();
            }
            else Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverSide = hoverTheme = hoverMin = hoverClose = 0;
            for (int i = 0; i < 5; i++) hoverNav[i] = 0;
            Cursor = Cursors.Default;
            // 把「鼠标已离开」告诉当前页，免得卡片悬停高亮一直亮着
            Pages[Cur].OnMove(new PointF(-9999f, -9999f));
            Invalidate();
        }

        /// <summary>
        /// 自检：在真实 span 上跑一遍「双击 → 复制 → 弹提示」，校验剪贴板内容并存图。
        /// </summary>
        public void SelfTestSel(string png)
        {
            Pages[Cur].Scroll = 0;
            Invalidate();
            Update();
            int i = TextSelect.Find("10.105");
            Log.I("selftest spans=" + TextSelect.Count + " find=" + i);
            if (i >= 0)
            {
                PointF c = TextSelect.Center(i);
                int got2;
                bool hitOk = TextSelect.Hit(c, out got2);
                Log.I("selftest hit=" + hitOk + " idx=" + got2 + " expect=" + i
                    + " at=" + c.X.ToString("0.0") + "," + c.Y.ToString("0.0"));
                CopyText(TextSelect.GetSpan(i));
                toastAt = DateTime.Now.AddMilliseconds(-400);   // 让提示直接处在完全显示状态，方便截图
                string got = "";
                try { got = Clipboard.GetText(); } catch { }
                Log.I("selftest toast=[" + toastText + "] clip=[" + got + "]");
            }
            Invalidate();
            Update();
            if (!string.IsNullOrEmpty(png))
            {
                using (Bitmap bmp = new Bitmap(Width, Height))
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }

        // ---------- 文本复制 ----------
        ContextMenuStrip copyMenu;

        void ShowMenu(PointF p)
        {
            int si;
            if (!TextSelect.Hit(p, out si)) return;

            if (copyMenu == null) copyMenu = new ContextMenuStrip();
            else copyMenu.Items.Clear();

            copyMenu.Font = Skin.F(9.5f);

            string one = TextSelect.GetSpan(si);
            if (!string.IsNullOrEmpty(one))
                copyMenu.Items.Add("复制「" + Ellip(one) + "」", null, delegate { CopyText(one); });
            copyMenu.Items.Add("复制本页全部文字", null, delegate { CopyText(TextSelect.GetPageText()); });

            copyMenu.Show(Cursor.Position);
        }

        static string Ellip(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length <= 16) return s;
            return s.Substring(0, 16) + "…";
        }

        void CopyText(string s)
        {
            if (s == null) return;
            s = s.Trim();
            if (s.Length == 0) return;
            try { Clipboard.SetText(s); }
            catch (Exception ex) { Log.I("copy: " + ex.Message); return; }
            ShowToast(s);
        }

        // ---------- 复制成功提示 ----------

        const double ToastLife = 1500;   // 总时长
        const double ToastIn = 130;      // 淡入
        const double ToastOut = 300;     // 淡出

        string toastText;
        DateTime toastAt;
        Timer toastTimer;

        void ShowToast(string what)
        {
            toastText = what;
            toastAt = DateTime.Now;
            if (toastTimer == null)
            {
                toastTimer = new Timer();
                toastTimer.Interval = 16;
                toastTimer.Tick += delegate
                {
                    if ((DateTime.Now - toastAt).TotalMilliseconds > ToastLife)
                    {
                        toastTimer.Stop();
                        toastText = null;
                    }
                    Invalidate();
                };
            }
            toastTimer.Start();
            Invalidate();
        }

        /// <summary>复制成功的小胶囊：贴在内容区顶部居中，淡入淡出，带一个对勾。</summary>
        void DrawToast(Graphics g)
        {
            if (toastText == null) return;
            double el = (DateTime.Now - toastAt).TotalMilliseconds;
            if (el > ToastLife) { toastText = null; return; }

            float a = 1f;
            if (el < ToastIn) a = (float)(el / ToastIn);
            else if (el > ToastLife - ToastOut) a = (float)((ToastLife - el) / ToastOut);
            if (a < 0.02f) return;

            string body = toastText.Length <= 18 ? toastText : toastText.Substring(0, 18) + "…";
            string line = "已复制 · " + body;
            Font f = Skin.FB(13.5f);
            SizeF ts = g.MeasureString(line, f);

            float padX = Dpi.F(18), ico = Dpi.F(20), gap = Dpi.F(9);
            float w = padX * 2 + ico + gap + ts.Width;
            float h = Dpi.F(46);
            float rise = (1f - a) * Dpi.F(6);
            RectangleF box = new RectangleF(
                View.X + (View.Width - w) / 2f,
                View.Y + Dpi.F(40) - rise,
                w, h);

            // 投影
            using (SolidBrush sb = new SolidBrush(Color.FromArgb((int)(38 * a), 0, 0, 0)))
            using (GraphicsPath sp = Theme.Round(new RectangleF(box.X, box.Y + Dpi.F(2), box.Width, box.Height), h / 2f))
                g.FillPath(sb, sp);

            // 底 + 细边
            using (SolidBrush sb = new SolidBrush(Color.FromArgb((int)(236 * a), 34, 38, 52)))
            using (GraphicsPath sp = Theme.Round(box, h / 2f))
                g.FillPath(sb, sp);
            using (Pen pn = new Pen(Color.FromArgb((int)(120 * a), 124, 132, 252), Dpi.F(1)))
            using (GraphicsPath sp = Theme.Round(box, h / 2f))
                g.DrawPath(pn, sp);

            // 左侧对勾圆点
            RectangleF ic = new RectangleF(box.X + padX, box.Y + (h - ico) / 2f, ico, ico);
            using (SolidBrush sb = new SolidBrush(Color.FromArgb((int)(255 * a), 76, 196, 138)))
                g.FillEllipse(sb, ic);
            using (Pen pn = new Pen(Color.FromArgb((int)(255 * a), 255, 255, 255), Math.Max(1.4f, Dpi.F(1.6f))))
            {
                pn.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pn.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                PointF[] pts = new PointF[]
                {
                    new PointF(ic.X + ico * 0.26f, ic.Y + ico * 0.52f),
                    new PointF(ic.X + ico * 0.44f, ic.Y + ico * 0.70f),
                    new PointF(ic.X + ico * 0.75f, ic.Y + ico * 0.32f)
                };
                g.DrawLines(pn, pts);
            }

            Skin.TextC(g, line, f, Color.FromArgb((int)(255 * a), 255, 255, 255),
                new RectangleF(ic.Right + gap, box.Y, box.Width - (ic.Right - box.X) - gap - padX, h));
        }

        void Hover(Point p)
        {
            hoverSide = rSide.Contains(p) ? 1 : 0;
            hoverTheme = rTheme.Contains(p) ? 1 : 0;
            hoverMin = rMin.Contains(p) ? 1 : 0;
            hoverClose = rClose.Contains(p) ? 1 : 0;
            for (int i = 0; i < 5; i++) hoverNav[i] = (Expanded && rNav[i].Contains(p)) ? 1 : 0;
        }

        void ToggleNight()
        {
            Skin.SetNight(!AppState.Night);
            AppState.Save();
            for (int i = 0; i < Pages.Length; i++) Pages[i].Layout();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (View.Contains(e.Location)) Pages[Cur].OnWheel(e.Delta, ContentPoint(e.Location));
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            Pages[Cur].OnKeyDown(e);
        }

        /// <summary>双击一条文字：整条复制。不用拖选——字符级定位靠前缀宽度测量，会差几个像素。</summary>
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (!View.Contains(e.Location)) return;
            int si;
            if (TextSelect.Hit(ContentPoint(e.Location), out si))
                CopyText(TextSelect.GetSpan(si));
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            Pages[Cur].OnChar(e.KeyChar);
        }
    }
}
