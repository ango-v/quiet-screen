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
        public bool SelfTest;
        int dbgFrames; double dbgSum, dbgMax; DateTime dbgStart;

        void DbgPerf(string tag)
        {
            double span = (DateTime.Now - dbgStart).TotalMilliseconds;
            System.IO.File.AppendAllText(System.IO.Path.GetTempPath() + "qs_perf.txt",
                tag + " frames=" + dbgFrames + " span=" + span.ToString("0") + "ms avg="
                + (dbgFrames > 0 ? dbgSum / dbgFrames : 0).ToString("0.0") + "ms max="
                + dbgMax.ToString("0.0") + "ms\r\n");
            dbgFrames = 0; dbgSum = 0; dbgMax = 0; dbgStart = DateTime.Now;
        }
        const float ExpandMs = 0.34f;
        int layoutW, layoutH;   // 本帧布局依据的可见区尺寸（动画中 ClientSize 会滞后一帧）
        int curX, curY;         // 非动画时的真实窗口左上角

        // ---- 展开动画的几何模型 ----
        // 动画期间窗口位置和尺寸一个字都不改，恒定停在「宽版大框」上；变的是窗口内的
        // 可见矩形（regX/regY/regW/regH），用 Window Region 裁出来。
        // 之所以这么绕：只要每帧去挪窗口，DWM 就会把上一帧的位图按新位置搬一次，
        // 新内容永远晚一帧到，跑起来就是拖影 + 边缘抖 —— 这不是掉帧，是窗口动画的物理上限。
        // 窗口钉死之后，DWM 只有一张不动的位图和一块会变的裁剪区，不存在「搬图晚一拍」。
        int regX, regY, regW, regH;
        int frameX, frameY, frameW, frameH;
        bool framed;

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
        const int HK_ID = 0x5201;   // 不能撞 Blanker 的 0x5151~（退出息屏热键）
        const int HK_ID_P = 0x5202; // 随时进 / 出息屏
        const uint MOD_ALT = 0x0001, MOD_CTRL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;
        const uint VK_OEM_3 = 0xC0, VK_B = 0x42;
        public bool HotKeyOk;
        public bool HotKeyPrivacyOk;

        // 键盘钩子兜底：Ctrl+Shift 常被输入法/系统当"切换输入语言"先吃掉，
        // RegisterHotKey 明明注册成功，按下却不来消息。钩子能先拿到按键。
        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vKey);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr GetModuleHandle(string lpModuleName);

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT
        {
            public uint vkCode, scanCode, flags, time;
            public IntPtr dwExtraInfo;
        }

        IntPtr hookHandle;
        LowLevelKeyboardProc hookProc;   // 必须留住引用，否则被回收后钩子直接失效
        static DateTime lastHk = DateTime.MinValue;
        static ShellForm hookOwner;

        IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && (wParam == (IntPtr)0x0100 || wParam == (IntPtr)0x0104))
                {
                    KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (k.vkCode == VK_OEM_3
                        && (GetAsyncKeyState(0x11) & 0x8000) != 0   // Ctrl
                        && (GetAsyncKeyState(0x10) & 0x8000) != 0)  // Shift
                    {
                        ShellForm o = hookOwner;
                        if (o != null && (DateTime.Now - lastHk).TotalMilliseconds > 250)
                        {
                            lastHk = DateTime.Now;
                            try { o.BeginInvoke(new MethodInvoker(o.ShowUp)); }
                            catch { }
                        }
                    }
                }
            }
            catch { }
            return CallNextHookEx(hookHandle, nCode, wParam, lParam);
        }

        void InstallHook()
        {
            if (hookHandle != IntPtr.Zero) return;
            try
            {
                hookProc = new LowLevelKeyboardProc(HookCallback);
                hookOwner = this;
                hookHandle = SetWindowsHookExW(13, hookProc, GetModuleHandle(null), 0);
                Log.I("kbdhook=" + (hookHandle != IntPtr.Zero));
            }
            catch (Exception ex) { Log.I("kbdhook err " + ex.Message); }
        }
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
                   | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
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

            Pages[0] = new TimerPage();            Pages[1] = new MonitorPage();            Pages[2] = new ProcessPage();            Pages[3] = new DevicePage();            Pages[4] = new SettingsPage();            for (int i = 0; i < Pages.Length; i++) Pages[i].Host = this;

            // 窗口本身就是一块固定大小的画布（宽版尺寸），可见区由 Region 从中间裁出来。
            // 这样展开/收起全程不换窗口尺寸，合成器拿不到中间态，也就没有那一闪。
            Size cs0 = CompactSize(), ws0 = WideSize();
            ClientSize = ws0;
            curX = Left; curY = Top;
            regX = (ws0.Width - cs0.Width) / 2;
            regY = (ws0.Height - cs0.Height) / 2;
            regW = cs0.Width; regH = cs0.Height;
            LayoutAll(regW, regH);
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
            Probe.StartPerfLoop();

            // 息屏结束（到点、热键、会话被锁）把主界面还回来，别让程序留在隐形状态
            Blanker.Ended += delegate
            {
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((Action)delegate
                    {
                        if (Blanker.Active) return;
                        if (!Visible) Show();
                        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                        Activate();
                    });
                }
                catch { }
            };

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
                Redraw();
            };
            warm.Start();

            Blanker.Ended += BlankerEnded;
            BuildTray();
        }

        // 分层窗口：整张画面由我们自己画好、带透明度提交，系统不做任何搬运或边框描边
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCorners();
            // Win11 会给每个窗口描一圈 1px 边框，圆角自绘窗口上就是一道白缝
            try { int none = unchecked((int)0xFFFFFFFE); Native.DwmSetWindowAttribute(Handle, 34, ref none, 4); } catch { }
            // 关掉 DWM 自带的窗口过渡：首次展开时它会插一段淡入/伸展，表现为边上闪一下
            try { int noT = 1; Native.DwmSetWindowAttribute(Handle, 3, ref noT, 4); } catch { }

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
            Log.I("hotkey Ctrl+Shift+~ registered=" + HotKeyOk + (HotKeyOk ? "" : " (守护占着，走键盘钩子)"));
            try { HotKeyPrivacyOk = RegisterHotKey(Handle, HK_ID_P, MOD_CTRL | MOD_ALT | MOD_NOREPEAT, VK_B); }
            catch { HotKeyPrivacyOk = false; }
            Log.I("hotkey Ctrl+Alt+B registered=" + HotKeyPrivacyOk);
            InstallHook();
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
            // 动画帧不归这里管：圆角由 ApplyRegion 按当前可见矩形切，窗口本身是个大框。
            if (framed) return;
            if (Expanded)
            {
                // 铺满整窗：清裁剪，交给 DWM 圆角（抗锯齿的，比自己裁好看）
                if (Region != null) { Region o = Region; Region = null; o.Dispose(); }
                try
                {
                    int pref = Native.DWMWCP_ROUND;
                    Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
                }
                catch { }
                return;
            }
            // 紧凑态只是大画布中间挖出来的一块，DWM 圆角认不出这块，得自己裁圆
            ApplyRegion(Dpi.F(22f));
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
            Size cs = CompactSize(), ws = WideSize();
            int x = wa.X + (wa.Width - cs.Width) / 2 - (ws.Width - cs.Width) / 2;
            int y = wa.Y + (wa.Height - cs.Height) / 2 - (ws.Height - cs.Height) / 2;
            if (x < wa.X) x = wa.X;
            if (y < wa.Y) y = wa.Y;
            if (x + ws.Width > wa.Right) x = wa.Right - ws.Width;
            if (y + ws.Height > wa.Bottom) y = wa.Bottom - ws.Height;
            Location = new Point(x, y);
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

            // 预热：先按整块画布画一帧，让 DWM 把 900x620 的表面先分配好，再回到紧凑块。
            // 不预热的话第一次展开要给新增区域现分配表面，边缘会露一下白。
            // 这时入场遮罩还没抬起，用户看不到这一步。
            try
            {
                int cw = ClientSize.Width, ch = ClientSize.Height;
                if (Region != null) { Region o = Region; Region = null; o.Dispose(); }
                LayoutAll(cw, ch);
                Redraw();
                Update();
            }
            catch { }
            LayoutAll(regW, regH);
            ApplyCorners();
            Redraw();

            appearDir = 1;
            if (SelfTest)
            {
                dbgStart = DateTime.Now;
                Timer st = new Timer();
                st.Interval = 1600;
                st.Tick += delegate
                {
                    st.Stop(); st.Dispose();
                    dbgFrames = 0; dbgSum = 0; dbgMax = 0; dbgStart = DateTime.Now;
                    SetExpanded(true);
                    Timer st2 = new Timer();
                    st2.Interval = 2600;
                    st2.Tick += delegate
                    {
                        st2.Stop(); st2.Dispose();
                        DbgPerf("expand");
                        SetExpanded(false);
                        Timer st3 = new Timer();
                        st3.Interval = 2200;
                        st3.Tick += delegate
                        {
                            st3.Stop(); st3.Dispose();
                            DbgPerf("collapse");
                            Close();
                        };
                        st3.Start();
                    };
                    st2.Start();
                };
                st.Start();
            }
            if (ShotPath != null)
            {
                if (ShotWide) SetExpanded(true);
                if (ShotSizeW > 0 && ShotSizeH > 0)
                    ClientSize = new Size(Dpi.I(ShotSizeW), Dpi.I(ShotSizeH));
                if (ShotMode >= 0)
                {
                    AppState.Mode = ShotMode;
                    TimerPage tpShot = Pages[0] as TimerPage;
                    if (tpShot != null) tpShot.SyncMode();   // 滚轮按模式各记各的时间，切模式要重新装
                }
                if (ShotTheme >= 0) { Skin.SetNight(ShotTheme == 1); NightAnim = Skin.Night; }
                if (!string.IsNullOrEmpty(ShotSkin)) { Skin.SetSkin(ShotSkin); AppState.Skin = Skin.Name; }
                if (ShotPath.IndexOf("perf") >= 0)
                {
                    Cur = 2;
                    ProcessPage ppShot = Pages[2] as ProcessPage;
                    if (ppShot != null) ppShot.ShowPerf();
                    Probe.PerfActive = true;
                }
                else if (ShotPath.IndexOf("process") >= 0) Cur = 2;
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
                        Redraw();
                        Update();
                        float maxScroll = Pages[Cur].ScrollMax;
                        Pages[Cur].Scroll = ShotScroll >= 9000 ? maxScroll
                                        : Math.Min(ShotScroll, maxScroll);
                        Redraw();
                        Update();
                        // 文件名带 selall 时，顺带把整页文字抓出来核对一遍
                        if (ShotPath.IndexOf("selall") >= 0)
                        {
                            Log.I("alltext spans=" + TextSelect.Count
                                + " text=[" + TextSelect.GetPageText().Replace("\r\n", " ⏎ ") + "]");
                        }
                        using (Bitmap bmp = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height),
                                   System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
                        {
                            using (Graphics sg = Graphics.FromImage(bmp))
                            {
                                sg.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                                sg.Clear(Color.Transparent);
                                sg.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                                PaintContent(sg, bmp);
                            }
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
            try { if (hookHandle != IntPtr.Zero) { UnhookWindowsHookEx(hookHandle); hookHandle = IntPtr.Zero; } } catch { }
            try { if (HotKeyOk) { UnregisterHotKey(Handle, HK_ID); HotKeyOk = false; } }
            catch { }
            try { if (HotKeyPrivacyOk) { UnregisterHotKey(Handle, HK_ID_P); HotKeyPrivacyOk = false; } }
            catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } }
            catch { }
            try { Blanker.Stop(); } catch { }
            base.OnFormClosing(e);
        }

        /// <summary>随时进出息屏：请系统关闭显示器，鼠标碰不亮，双击或按任意键醒。</summary>
        public void TogglePrivacy()
        {
            try
            {
                if (Blanker.Active) { Blanker.Stop(); return; }
                Hide();   // 主界面不能留在屏幕上
                Blanker.Start(AppState.After, AppState.BgImage);
            }
            catch (Exception ex) { Log.I("toggle privacy: " + ex.Message); }
        }

        void BuildTray()
        {
            try
            {
                tray = new NotifyIcon();
                tray.Icon = IconFactory.Render(32) != null ? Icon.FromHandle(IconFactory.Render(32).GetHicon()) : SystemIcons.Application;
                tray.Text = "静屏 · 定时熄屏 / 定时关机";
                tray.Visible = false;
                tray.ContextMenuStrip = null;
                tray.MouseUp += delegate(object s2, MouseEventArgs e2)
                {
                    if (e2.Button == MouseButtons.Right) ShowTrayMenu();
                };
                tray.DoubleClick += delegate { ShowUp(); };
            }
            catch (Exception ex) { Log.I("tray: " + ex.Message); }
        }

        // ---------------- 托盘右键：走系统原生菜单 ----------------
        // 自己画的 ContextMenuStrip 在 Win11 上是老式方角浅色块，和任务管理器右键菜单不是一个东西。
        // 交给 TrackPopupMenu，样式、圆角、深浅色、快捷键分栏全部由系统负责。
        const uint MF_STRING = 0x00000000;
        const uint MF_SEPARATOR = 0x00000800;
        const uint MF_GRAYED = 0x00000001;
        const uint TPM_RIGHTBUTTON = 0x0002;
        const uint TPM_NONOTIFY = 0x0080;
        const uint TPM_RETURNCMD = 0x0100;
        const uint TPM_LEFTALIGN = 0x0000;

        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
        static extern bool AppendMenu(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string lpNewItem);
        [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr hMenu);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();

        void ShowTrayMenu()
        {
            IntPtr menu = IntPtr.Zero;
            try
            {
                bool running = false;
                TimerPage tp = Pages[0] as TimerPage;
                if (tp != null) running = tp.Running;

                menu = CreatePopupMenu();
                AppendMenu(menu, MF_STRING, (IntPtr)1, "打开静屏(&O)");
                AppendMenu(menu, MF_STRING, (IntPtr)2, (running ? "取消倒计时(&S)" : "开始倒计时(&S)"));
                AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
                AppendMenu(menu, MF_STRING, (IntPtr)4, "立即息屏(&B)\tCtrl+Alt+B");
                AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
                AppendMenu(menu, shutdownPending ? MF_STRING : MF_STRING | MF_GRAYED, (IntPtr)6, "取消计划关机(&C)");
                AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
                AppendMenu(menu, MF_STRING, (IntPtr)8, "退出(&X)");

                // 这两句是原生菜单的标准前置：不设前台，点空白处菜单不消失
                SetForegroundWindow(Handle);
                Point pt = Cursor.Position;
                int prevMode = 1;
                try { prevMode = SetPreferredAppMode(2); FlushMenuThemes(); } catch { }
                int cmd = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY | TPM_LEFTALIGN,
                                         pt.X, pt.Y, 0, Handle, IntPtr.Zero);
                try { SetPreferredAppMode(prevMode <= 0 ? 1 : prevMode); FlushMenuThemes(); } catch { }
                SendMessage(Handle, 0x0000 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);
                DestroyMenu(menu);
                menu = IntPtr.Zero;

                switch (cmd)
                {
                    case 1: ShowUp(); break;
                    case 2:
                        ShowUp();
                        if (tp != null) tp.ToggleRun();
                        break;
                    case 4: TogglePrivacy(); break;
                    case 6:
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
                        break;
                    case 8: Close(); break;
                }
            }
            catch (Exception ex)
            {
                if (menu != IntPtr.Zero) { try { DestroyMenu(menu); } catch { } }
                Log.I("tray menu: " + ex.Message);
            }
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
            if (expandAnim || framed) return;
            if (ShotPath != null) { LayoutAll(); Redraw(); return; }
            // 用户看到的尺寸由可见区决定，窗口本身是固定画布，按可见区重排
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
                    Redraw();
                };
            }
            resizeTimer.Stop();
            resizeTimer.Start();
            Redraw();
        }

        // ================= 布局 =================
        /// <summary>紧凑形态尺寸：优先用用户上次拖出来的大小，没拖过就用预设。</summary>
        Size CompactSize()
        {
            int w = AppState.WinW, h = AppState.WinH;
            // 上限卡在宽版以内：这两个值一旦被写成大框尺寸，紧凑态就等于整窗，界面会散掉
            if (w < 340 || w > (int)WWide - 80) w = (int)WCompact;
            if (h < 420 || h > (int)HWide - 40) h = (int)HCompact;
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
            // 窗口是固定画布，布局要按可见区算，不是按整窗
            int w = regW > 0 ? regW : ClientSize.Width;
            int h = regH > 0 ? regH : ClientSize.Height;
            LayoutAll(w, h);
        }

        /// <summary>
        /// 显式尺寸版：动画帧里刚 set 完 ClientSize，读回来可能还是上一帧的值，
        /// 内容会比窗口大一圈（右侧被裁）。所以直接把这一帧的目标尺寸喂进来。
        /// </summary>
        void LayoutAll(int cw, int ch, bool onlyCurrent = false)
        {
            layoutW = cw; layoutH = ch;
            if (!framed && regW <= 0) { regW = cw; regH = ch; }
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
            if (!framed) { curX = Left; curY = Top; }   // 非动画状态下 WinForms 的值才可信，先校准一次

            if (ShotPath != null)
            {
                // 截图要的是稳定的一帧，不跑动画：直接把窗口摆到目标尺寸
                expandAnim = false;
                expandT = on ? 1f : 0f;
                Size sz = on ? WideSize() : CompactSize();
                SetWindowPos(Handle, IntPtr.Zero, curX, curY, sz.Width, sz.Height,
                    SWP_NOZORDER | SWP_NOACTIVATE);
                framed = false; frameW = frameH = 0;
                regX = 0; regY = 0; regW = sz.Width; regH = sz.Height;
                Region ro = Region; Region = null; if (ro != null) ro.Dispose();
                LayoutAll(sz.Width, sz.Height, false);
                Redraw();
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
            // ResizeRedraw 会在每次改尺寸时自动把整窗标脏，跟我们在 tick 里的重绘重复一遍，
            // 一帧画两次就是这么来的。动画期间自己管重绘，结束再打开。
            SetStyle(ControlStyles.ResizeRedraw, false);
            // 关掉 DWM 自己的窗口过渡：默认它会给位置/尺寸变化加一段插值动画，
            // 我们每 16ms 就改一次几何，两层动画叠在一起就拖出残影。
            int noT = 1;
            Native.DwmSetWindowAttribute(Handle, 3, ref noT, 4);   // DWMWA_TRANSITIONS_FORCEDISABLED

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
        /// 按进度更新「可见矩形」。窗口几何整段动画不动，只改裁剪区域 + 重排布局。
        /// </summary>
        void ApplyExpandRect(float t, bool full)
        {
            Size cs = CompactSize(), ws = WideSize();
            int w = (int)Math.Round(cs.Width + (ws.Width - cs.Width) * t);
            int h = (int)Math.Round(cs.Height + (ws.Height - cs.Height) * t);
            if (w < Dpi.I(200)) w = Dpi.I(200);
            if (h < Dpi.I(200)) h = Dpi.I(200);

            // 窗口本身一个字都不动，只改窗口内的可见区。改窗口几何会让合成器抓到中间态，那就是闪。
            framed = true;
            frameW = ClientSize.Width; frameH = ClientSize.Height;
            regW = w; regH = h;
            regX = (frameW - w) / 2;
            regY = (frameH - h) / 2;
            ApplyRegion(Dpi.F(22f - 4f * t));

            // 动画帧只排当前页：五页一起排每帧多花几毫秒，掉帧就是这么来的
            LayoutAll(w, h, !full);
        }

        /// <summary>设置可见区域。铺满整窗时清掉裁剪，交回 DWM 圆角。</summary>
        void ApplyRegion(float rad)
        {
            // 不再用系统裁剪区：窗口形状改由提交的像素透明度决定，
            // 系统永远不会给窗口描边，也不会在可见区扩容时补出白边。
            if (Region != null) { Region o = Region; Region = null; o.Dispose(); }
        }

        /// <summary>动画收尾：窗口尺寸全程不变，只把可见区收到目标状态。</summary>
        void FinishFrame()
        {
            if (!framed) return;
            framed = false;
            if (Expanded)
            {
                regX = 0; regY = 0; regW = ClientSize.Width; regH = ClientSize.Height;
                Region o = Region; Region = null; if (o != null) o.Dispose();
                layoutW = regW; layoutH = regH;
                try
                {
                    int pref = Native.DWMWCP_ROUND;
                    Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
                }
                catch { }
            }
            else
            {
                Size cs = CompactSize();
                regW = cs.Width; regH = cs.Height;
                regX = (ClientSize.Width - cs.Width) / 2;
                regY = (ClientSize.Height - cs.Height) / 2;
                ApplyRegion(Dpi.F(22f));
                LayoutAll(regW, regH, false);
            }
        }

        public void Go(int i)
        {
            if (i < 0 || i >= Pages.Length) return;
            if (!Expanded && i != 0) return;
            Cur = i;
            Probe.PerfActive = Pages[Cur].WantsPerf;
            Pages[Cur].OnShow();
            Redraw();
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

        /// <summary>自检：点亮性能页某张可点卡片的悬停态（1 CPU / 2 内存 / 3 磁盘）。</summary>
        public void SelfTestPerfHover(int code)
        {
            ProcessPage p = Pages[2] as ProcessPage;
            if (p != null) p.SelfTestPerfHover(code);
            Redraw();
        }

        /// <summary>自检：照真实点击的路子（OnDown）点一下性能页的某张卡。</summary>
        public void SelfTestPerfClick(int code)
        {
            ProcessPage p = Pages[2] as ProcessPage;
            if (p != null) p.SelfTestPerfClick(code);
            Redraw();
        }

        /// <summary>自检：直接走一遍"设定时间 → 开始倒计时"。</summary>
        public void SelfTestCountdown(int seconds)
        {
            TimerPage t = Pages[0] as TimerPage;
            if (t != null) t.StartWith(seconds);
        }

        /// <summary>自检：息屏、关机各开一条，验证两条倒计时能并存。</summary>
        public void SelfTestCountdownBoth(int a, int b)
        {
            TimerPage t = Pages[0] as TimerPage;
            if (t != null) t.StartTwoForTest(a, b);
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
                    // 动画结束后把窗口收回真实尺寸、清掉裁剪
                    FinishFrame();
                    resizing = false;
                    DropBackdrop();
                    if (resizeTimer != null) resizeTimer.Stop();
                    if (uiTimer != null) uiTimer.Interval = 8;
                    Theme.FastPaint = false;
                    SetStyle(ControlStyles.ResizeRedraw, true);

                    // 解锁后立刻补一帧，别把冻结时的旧画面留在屏幕上
                    Redraw();
                    Update();
                }
                else
                {
                    // 同步画完这一帧，再交给 DwmFlush 对齐屏幕刷新：两者配合才能既不错帧也不抖。
                    DateTime f0 = DateTime.Now;
                    Redraw();
                    double dt = (DateTime.Now - f0).TotalMilliseconds;
                    dbgFrames++; dbgSum += dt; if (dt > dbgMax) dbgMax = dt;
                    paintedNow = true;
                }
                anim = true;
            }

            if (appearDir > 0 && appear < 1f) { appear = Math.Min(1f, appear + 0.09f); anim = true; }

            Pages[Cur].OnTick();
            // 倒计时不能跟着当前页走：切到别的页之后 TimerPage 就收不到 tick，
            // 到点永远不执行。这里给它补一脚，代价只有「秒数变了才重画」。
            if (Cur != 0)
            {
                TimerPage tp = Pages[0] as TimerPage;
                if (tp != null && tp.AnyRunning) tp.OnTick();
            }
            if (SpinMode) SelfTestSpin();

            // 静止页面不再逐帧空转：只有动画中、或当前页确实在动时才重画。
            if (!paintedNow && (anim || Pages[Cur].Busy)) Redraw();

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
                // 性能卡片露出来时才跑 WMI 后台采集（磁盘活动率 / 分网卡速率）
                bool perfOn = Pages[Cur].WantsPerf;
                Probe.PerfActive = perfOn;
                // 网卡/磁盘速率采样每次要 20~30ms，只有"传完自动关机"和监控页真正需要；
                // 停在别的页面时直接跳过，空闲占用从 5% 掉到 0.x%。
                if (AppState.AutoOffOnTransfer || Cur == 1 || perfOn)
                {
                    Probe.TickNet();
                    Probe.TickDisk();
                }
                Probe.TickCpu();
                Probe.TickMem();
                if (Cur == 1 || Cur == 2) Probe.TickProcs();
                if ((DateTime.Now - lastSlow).TotalSeconds > 3)
                {
                    lastSlow = DateTime.Now;
                    Probe.ReadNetInfo();
                }
                AutoShutdownTick();
                // 双保险：拖窗口、长时间离屏时 UI 定时器可能停摆，到点必须还能执行
                TimerPage tp0 = Pages[0] as TimerPage;
                if (tp0 != null) tp0.CheckFinish();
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

            // 只认下行。磁盘写入是全机行为（系统日志、缓存、各种同步），上行更是常年不停，
            // 把它们算进来就等于「永远在传输」，传完自动关机永远等不到安静的那一刻。
            bool busy = Probe.DownBps > 1048576;
            if (busy)
            {
                transferSeen = true;
                idleSeconds = 0;
                return;
            }
            if (!transferSeen) return;

            bool quiet = Probe.DownBps < 131072;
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
            Redraw();
        }

        // ================= 绘制 =================
        // 自绘窗口：不让系统擦背景，否则拖动/滚动时会先闪一下底色
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0014) { m.Result = (IntPtr)1; return; }   // WM_ERASEBKGND

            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HK_ID)   // Ctrl + Shift + ~ 呼出
            {
                // 钩子和热键可能同时到，250ms 内只认一次
                if ((DateTime.Now - lastHk).TotalMilliseconds > 250)
                {
                    lastHk = DateTime.Now;
                    ShowUp();
                }
                return;
            }

            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HK_ID_P)   // Ctrl + Alt + B 随时进 / 出防窥
            {
                TogglePrivacy();
                return;
            }
            // 系统会顺手给 sizewe / sizenwse 光标，比自己写一套靠谱。
            if (m.Msg == 0x0084)   // WM_NCHITTEST
            {
                base.WndProc(ref m);
                // 整块画布都是窗口区，可见方块之外一律把点击让给桌面
                int lp0 = unchecked((int)(long)m.LParam);
                Point hp = PointToClient(new Point(
                    unchecked((short)(lp0 & 0xFFFF)), unchecked((short)((lp0 >> 16) & 0xFFFF))));
                if (hp.X < regX || hp.Y < regY || hp.X >= regX + regW || hp.Y >= regY + regH)
                    m.Result = (IntPtr)(-1);   // HTTRANSPARENT
                return;   // 窗口是固定尺寸的画布，边缘不参与缩放
                if (m.Result.ToInt32() == 1)
                {
                    int lp = unchecked((int)(long)m.LParam);
                    Point cp = PointToClient(new Point(
                        unchecked((short)(lp & 0xFFFF)), unchecked((short)((lp >> 16) & 0xFFFF))));
                    // 动画期间可见区只是大框中间的一块，边界和原点都要按它算
                    cp = new Point(cp.X - regX, cp.Y - regY);
                    int w = regW > 0 ? regW : ClientSize.Width;
                    int h = regH > 0 ? regH : ClientSize.Height;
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
            // 以前这里压着两团很大的彩色光晕，任何主题都长得像同一张 SaaS 落地页。
            // 现在只留一丝丝空气感，颜色交给卡片和强调色去说话。
            Theme.GlowFast(g, new RectangleF(-Dpi.F(150), -Dpi.F(170), Dpi.F(420), Dpi.F(420)),
                       Skin.P1, Skin.Night > .5f ? 16 : 10);
            Theme.GlowFast(g, new RectangleF(w - Dpi.F(260), h - Dpi.F(230),
                       Dpi.F(400), Dpi.F(400)), Skin.P2, Skin.Night > .5f ? 12 : 7);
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
            Render();
        }


        // 分层窗口表面：GDI+ 画到带 alpha 的 Bitmap（alpha 才准），再逐行拷进 DIB 交给系统
        Bitmap surface;
        IntPtr surfDc, surfBmp, surfOld, surfBits;
        int surfW, surfH;

        void EnsureSurface()
        {
            int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
            if (surface != null && surfW == w && surfH == h) return;
            ReleaseSurface();
            surfW = w; surfH = h;
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            surfDc = Native.CreateCompatibleDC(screenDc);
            Native.BITMAPINFO bi = new Native.BITMAPINFO();
            bi.bmiHeader.biSize = 40;
            bi.bmiHeader.biWidth = w;
            bi.bmiHeader.biHeight = -h;      // 自上而下，和 Bitmap 的行序一致
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = 0;
            surfBmp = Native.CreateDIBSection(surfDc, ref bi, 0, out surfBits, IntPtr.Zero, 0);
            surfOld = Native.SelectObject(surfDc, surfBmp);
            // 位图直接铺在这块内存上，画完即是要提交的像素，中途不拷贝
            surface = new Bitmap(w, h, w * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, surfBits);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }

        static bool bootLogged;

        void ReleaseSurface()
        {
            if (surfDc != IntPtr.Zero)
            {
                if (surfOld != IntPtr.Zero) Native.SelectObject(surfDc, surfOld);
                Native.DeleteDC(surfDc);
                surfDc = IntPtr.Zero;
            }
            if (surfBmp != IntPtr.Zero) { Native.DeleteObject(surfBmp); surfBmp = IntPtr.Zero; }
            if (surface != null) { surface.Dispose(); surface = null; }
        }

        /// <summary>把整张带透明底的画面提交给系统。窗口的可见形状完全由这里的像素决定。</summary>
        void Present()
        {
            if (surface == null || surfBits == IntPtr.Zero) return;
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            Native.ULSIZE size = new Native.ULSIZE(surfW, surfH);
            Native.ULPOINT src = new Native.ULPOINT(0, 0);
            // 位置交给窗口自己，这里只换内容：避免坐标换算把画面搬歪
            Native.BLENDFUNCTION bf = new Native.BLENDFUNCTION();
            bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = 1;
            Native.UpdateLayeredWindow(Handle, screenDc, IntPtr.Zero, ref size, surfDc, ref src, 0, ref bf, Native.ULW_ALPHA);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
            if (!bootLogged)
            {
                bootLogged = true;
                Log.I("boot " + (int)(DateTime.Now - AppState.BootAt).TotalMilliseconds + "ms");
            }
        }

        /// <summary>分层窗口收不到 WM_PAINT，所有“该刷新了”的地方统一走这里，同步重画并提交。</summary>
        public void Redraw()
        {
            Render();
        }

        void Render(bool doPresent = true)
        {
            EnsureSurface();
            if (surface == null) return;
            using (Graphics g = Graphics.FromImage(surface))
            {
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.Clear(Color.Transparent);
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                PaintContent(g, surface);
            }
            if (doPresent) Present();
        }

        void PaintContent(Graphics g, Bitmap target)
        {
            Theme.Smooth(g);
            // 圆角不再用 SetClip 硬裁：GDI+ 的 SetClip 不做抗锯齿，圆角边缘会留一圈毛刺灰边。
            // 现在整幅先画完，最后用「抗锯齿路径 + SourceCopy 填透明」把圆角外压成透明，
            // 边缘像素按覆盖率衰减 alpha，才是平滑的边。
            float cornerRad = Dpi.F(22f - 4f * expandT);
            // 动画期间可见区在窗口里偏了一截，整幅画面跟着平移过去
            if (regX != 0 || regY != 0) g.TranslateTransform(regX, regY);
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

            // 圆角外压成透明。GDI+ 的 SetClip 是二值的，SourceCopy 填透明也不出中间 alpha，
            // 所以这里直接改像素：四角按 4×4 超采样算覆盖率，边缘才是平滑的。
            if (target != null) ApplyRoundMask(target, regX, regY, layoutW, layoutH, cornerRad);

            if (sw != null) { sw.Stop(); PerfFrame(sw.Elapsed.TotalMilliseconds); }
        }

        /// <summary>
        /// 把可见圆角之外压成透明，边缘按覆盖率衰减 alpha。
        /// 直接改 DIB 像素：GDI+ 的 SetClip 只能二值裁切，圆角会留一圈毛刺。
        /// </summary>
        unsafe void ApplyRoundMask(Bitmap bmp, float rx, float ry, float rw, float rh, float rad)
        {
            if (bmp == null) return;
            int W = bmp.Width, H = bmp.Height;
            if (W <= 0 || H <= 0) return;

            System.Drawing.Imaging.BitmapData bd = bmp.LockBits(new Rectangle(0, 0, W, H),
                System.Drawing.Imaging.ImageLockMode.ReadWrite,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                byte* basePtr = (byte*)bd.Scan0;
                int stride = bd.Stride;

                // 1) 可见区外的边条（动画期间可见区在窗口里偏了一截）直接清零
                int bx0 = (int)Math.Floor(rx), by0 = (int)Math.Floor(ry);
                int bx1 = (int)Math.Ceiling(rx + rw), by1 = (int)Math.Ceiling(ry + rh);
                if (bx0 > 0 || by0 > 0 || bx1 < W || by1 < H)
                {
                    for (int y = 0; y < H; y++)
                    {
                        bool rowOut = y < by0 || y >= by1;
                        uint* row = (uint*)(basePtr + y * stride);
                        if (rowOut) { for (int x = 0; x < W; x++) row[x] = 0; continue; }
                        for (int x = 0; x < bx0; x++) row[x] = 0;
                        for (int x = Math.Max(bx1, 0); x < W; x++) row[x] = 0;
                    }
                }

                // 2) 四个角：按覆盖率衰减 alpha（PArgb 是预乘的，四个通道一起乘就对了）
                int n = (int)Math.Ceiling(rad) + 1;
                float cxs0 = rx + rad, cys0 = ry + rad;
                float cxs1 = rx + rw - rad, cys1 = ry + rh - rad;
                float r2 = rad * rad;
                float inLoop = (rad - 1.5f) * (rad - 1.5f);
                float outLoop = (rad + 1.5f) * (rad + 1.5f);
                for (int cyi = 0; cyi < 2; cyi++)
                {
                    for (int cxi = 0; cxi < 2; cxi++)
                    {
                        float ccx = cxi == 0 ? cxs0 : cxs1;
                        float ccy = cyi == 0 ? cys0 : cys1;
                        int sx0 = cxi == 0 ? (int)Math.Floor(rx) : (int)Math.Floor(cxs1);
                        int sy0 = cyi == 0 ? (int)Math.Floor(ry) : (int)Math.Floor(cys1);
                        for (int y = Math.Max(0, sy0); y < Math.Min(H, sy0 + n); y++)
                        {
                            float fy = y + 0.5f;
                            uint* row = (uint*)(basePtr + y * stride);
                            for (int x = Math.Max(0, sx0); x < Math.Min(W, sx0 + n); x++)
                            {
                                float fx = x + 0.5f;
                                float dx = fx - ccx, dy = fy - ccy;
                                float d2 = dx * dx + dy * dy;
                                // 完全在内 / 完全在外先快速判掉，只有压在弧上的像素才做超采样
                                if (d2 <= inLoop) continue;
                                if (d2 >= outLoop) { row[x] = 0; continue; }

                                int hit = 0;
                                for (int sy = 0; sy < 4; sy++)
                                    for (int sxx = 0; sxx < 4; sxx++)
                                    {
                                        float px = x + (sxx + 0.5f) * 0.25f;
                                        float py = y + (sy + 0.5f) * 0.25f;
                                        float ddx = px - ccx, ddy = py - ccy;
                                        if (ddx * ddx + ddy * ddy <= r2) hit++;
                                    }
                                if (hit >= 16) continue;
                                if (hit <= 0) { row[x] = 0; continue; }

                                byte* b = (byte*)(row + x);
                                b[0] = (byte)(b[0] * hit / 16);
                                b[1] = (byte)(b[1] * hit / 16);
                                b[2] = (byte)(b[2] * hit / 16);
                                b[3] = (byte)(b[3] * hit / 16);
                            }
                        }
                    }
                }
            }
            finally { bmp.UnlockBits(bd); }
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

            // 品牌方块跟当前主题同色：固定紫挂在橙/绿/粉主题上太割裂
            RectangleF brand = rBrand;
            IconFactory.DrawPlate(g, brand, Skin.P1, Skin.P2);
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
                case 4: return "settings";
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

        /// <summary>客户区坐标 → 布局坐标。动画期间可见区在窗口里偏了一截，先减掉。</summary>
        Point Lp(Point p)
        {
            return (regX == 0 && regY == 0) ? p : new Point(p.X - regX, p.Y - regY);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            PointF p = ContentPoint(Lp(e.Location));
            lastPt = Lp(e.Location);

            if (e.Button != MouseButtons.Left) return;

            if (rSide.Contains(Lp(e.Location))) { SetExpanded(!Expanded); return; }
            if (rTheme.Contains(Lp(e.Location))) { ToggleNight(); return; }
            if (rMin.Contains(Lp(e.Location))) { MinimizeToTaskbar(); return; }
            if (rClose.Contains(Lp(e.Location))) { Close(); return; }

            if (Expanded)
            {
                for (int i = 0; i < 5; i++)
                    if (rNav[i].Contains(Lp(e.Location))) { pressedNav = true; Go(i); return; }
            }

            if (View.Contains(Lp(e.Location)))
            {
                Pages[Cur].OnDown(p);
                return;
            }

            if (Head.Contains(Lp(e.Location)))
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
                    0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOCOPYBITS);
                return;
            }
            Hover(Lp(e.Location));

            // Capture 打开时（比如正在拖亮度滑块）即使鼠标越出可视区也要继续转发，
            // 否则拖到边上滑块就卡住不动了。
            bool inView = View.Contains(Lp(e.Location));
            if (inView || Capture)
                Pages[Cur].OnMove(ContentPoint(Lp(e.Location)));
            Cursor = (inView && Pages[Cur].HandAt(ContentPoint(Lp(e.Location))))
                ? Cursors.Hand : Cursors.Default;
            Redraw();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button == MouseButtons.Right)
            {
                if (View.Contains(Lp(e.Location)))
                {
                    PointF cp = ContentPoint(Lp(e.Location));
                    if (Pages[Cur].OnRight(cp)) return;
                    ShowMenu(cp);
                }
                return;
            }

            bool wasDrag = dragging;
            dragging = false;
            pressedNav = false;
            if (View.Contains(Lp(e.Location)) || Capture) Pages[Cur].OnUp(ContentPoint(Lp(e.Location)));
            if (wasDrag)
            {
                // 拖动结束补一次完整重绘，并恢复定时刷新
                Redraw();
                Update();
                uiTimer.Start();
            }
            else Redraw();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverSide = hoverTheme = hoverMin = hoverClose = 0;
            for (int i = 0; i < 5; i++) hoverNav[i] = 0;
            Cursor = Cursors.Default;
            // 把「鼠标已离开」告诉当前页，免得卡片悬停高亮一直亮着
            Pages[Cur].OnMove(new PointF(-9999f, -9999f));
            Redraw();
        }

        /// <summary>
        /// 自检：在真实 span 上跑一遍「双击 → 复制 → 弹提示」，校验剪贴板内容并存图。
        /// </summary>
        public void SelfTestSel(string png)
        {
            Pages[Cur].Scroll = 0;
            Redraw();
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
            Redraw();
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
                    Redraw();
                };
            }
            toastTimer.Start();
            Redraw();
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
            if (View.Contains(Lp(e.Location))) Pages[Cur].OnWheel(e.Delta, ContentPoint(Lp(e.Location)));
            Redraw();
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
            if (!View.Contains(Lp(e.Location))) return;
            int si;
            if (TextSelect.Hit(ContentPoint(Lp(e.Location)), out si))
                CopyText(TextSelect.GetSpan(si));
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            Pages[Cur].OnChar(e.KeyChar);
        }
    }
}
