using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>
    /// 息屏。运行在独立线程上，拥有自己的消息循环：
    /// 1) 主界面线程即使卡死，息屏线程仍能自己响应热键并退出；
    /// 2) 进程结束（崩溃 / 被杀）时窗口随进程销毁，不会把屏幕永久留在黑色；
    /// 3) 不使用任何全局输入钩子 —— 钩子超时会拖死整个系统的输入队列。
    ///
    /// 三种形态：
    ///   黑屏 —— 全屏纯 #000 遮罩，遮罩不进屏幕捕获，远程端看到的是真实桌面；
    ///   熄屏 —— 把物理屏背光写到 0（DDC/CI），桌面照常渲染，远程端照常可看可操作。
    ///           不支持 DDC 的屏用纯黑遮罩兜底。这是「关掉显示屏」而不是「盖一层黑」。
    ///   图屏 —— 遮罩上铺一张自定义图（读配置里的背景图），其余同黑屏。
    /// </summary>
    static class Blanker
    {
        public const int StyleOff = 0;     // 熄屏：把物理屏背光写到 0
        public const int StyleBlack = 1;   // 全屏纯黑遮罩
        public const int StyleCover = 2;   // 遮罩上铺自定义图

        static Session current;

        /// <summary>自检用：不把遮罩排除出屏幕捕获，这样抓屏能抓到它，用来核对像素是不是纯黑。</summary>
        internal static bool NoWda;

        public static bool Active { get { Session s = current; return s != null && s.Alive; } }
        public static int Style { get { Session s = current; return s == null ? -1 : s.Style; } }

        /// <summary>本次实际用上的退出热键文案（注册失败时为空）。</summary>
        public static volatile string ExitLabel = "Ctrl + Alt + P";

        /// <summary>遮罩结束（无论何种原因）时触发，回调可能不在 UI 线程。</summary>
        public static event EventHandler Ended;

        public static void Start(int style) { Start(style, null); }

        public static void Start(int style, string coverPath)
        {
            if (Active) return;
            Session s = new Session(style, coverPath);
            current = s;
            Thread t = new Thread(s.Run);
            t.IsBackground = true;
            t.Name = "QuietScreen.Blank";
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public static void Stop()
        {
            Session s = current;
            if (s != null) s.RequestClose();
        }

        internal static void RaiseEnded()
        {
            EventHandler h = Ended;
            if (h != null) { try { h(null, EventArgs.Empty); } catch { } }
        }

        // ---------- 熄屏残留恢复 ----------
        // 亮度是写进显示器的，进程被强杀就没人还原。把原值落到一个标记文件，
        // 下次启动先把它读回来，用户不会遇到「开机屏幕一片黑、以为是坏了」。

        static string DimFlag { get { return Path.Combine(Program.DataDir, "dim.flag"); } }

        internal static void WriteDimFlag(List<int> originals)
        {
            try
            {
                List<string> lines = new List<string>();
                for (int i = 0; i < originals.Count; i++) lines.Add(i + "=" + originals[i]);
                File.WriteAllLines(DimFlag, lines.ToArray());
            }
            catch { }
        }

        internal static void ClearDimFlag()
        {
            try { if (File.Exists(DimFlag)) File.Delete(DimFlag); } catch { }
        }

        /// <summary>上次异常退出留下了熄灭状态：把亮度还回去。</summary>
        public static void RecoverDim()
        {
            try
            {
                if (!File.Exists(DimFlag)) return;
                string[] lines = File.ReadAllLines(DimFlag);
                List<Brightness.Screen> scr = Brightness.Scan();
                int fixedCount = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq <= 0) continue;
                    int idx, orig;
                    if (!int.TryParse(lines[i].Substring(0, eq), out idx)) continue;
                    if (!int.TryParse(lines[i].Substring(eq + 1), out orig)) continue;
                    if (idx < scr.Count && scr[idx].Ok && orig > 0)
                    {
                        if (Brightness.Set(scr[idx], orig)) fixedCount++;
                    }
                }
                Brightness.Release(scr);
                Log.I("dim recovery: restored " + fixedCount + " screen(s)");
                ClearDimFlag();
            }
            catch (Exception ex) { Log.I("dim recovery: " + ex.Message); }
        }

        // ------------------------------------------------------------------

        sealed class Session
        {
            public volatile bool Alive = true;
            public readonly int Style;
            readonly string coverPath;
            readonly List<OverlayForm> forms = new List<OverlayForm>();
            readonly List<Brightness.Screen> lit = new List<Brightness.Screen>();
            readonly List<int> originals = new List<int>();
            ApplicationContext ctx;
            HotkeySink sink;
            System.Windows.Forms.Timer watch;
            DateTime started;
            int closeRequested;
            int watchTicks;
            bool hotkeyOk;
            int hotkeyId = 0x5151;
            readonly bool[] kPrev = new bool[256];
            readonly bool[] kCur = new bool[256];

            public Session(int style, string coverPath)
            {
                this.Style = style;
                this.coverPath = coverPath;
            }

            public void Run()
            {
                try
                {
                    Log.I("blank: start style=" + Style);
                    ctx = new ApplicationContext();

                    // 热键统一挂在一个不可见的小窗上，跟遮罩解耦
                    sink = new HotkeySink(this);
                    sink.Show();
                    try
                    {
                        string label;
                        hotkeyOk = TryHotkey(sink.Handle, out label);
                        // 注册成功用系统的；被占也无所谓，轮询兜底能保证 Ctrl+Alt+P 生效，
                        // 所以界面上统一只告诉用户这一个键。
                        ExitLabel = "Ctrl + Alt + P";
                        Log.I("blank: hotkey reg=" + (hotkeyOk ? label : "none") + " err=" + Marshal.GetLastWin32Error());
                    }
                    catch { }

                    if (Style == StyleOff) DimAll();

                    Screen[] screens = Screen.AllScreens;
                    bool needCover = Style != StyleOff || lit.Count < screens.Length;
                    if (needCover)
                    {
                        Image img = LoadCover();
                        for (int i = 0; i < screens.Length; i++)
                        {
                            OverlayForm f = new OverlayForm(this, screens[i].Bounds, img);
                            f.FormClosed += OnFormClosed;
                            forms.Add(f);
                        }
                        for (int i = 0; i < forms.Count; i++) forms[i].Show();
                    }

                    started = DateTime.UtcNow;
                    watch = new System.Windows.Forms.Timer();
                    watch.Interval = 60;
                    watch.Tick += WatchTick;
                    watch.Start();

                    // 安全兜底：最长 8 小时自动退出
                    System.Windows.Forms.Timer cap = new System.Windows.Forms.Timer();
                    cap.Interval = 1800000;
                    cap.Tick += delegate
                    {
                        if ((DateTime.UtcNow - started).TotalHours > 8.0)
                        {
                            Log.I("blank: 8h cap -> close");
                            RequestClose();
                        }
                    };
                    cap.Start();

                    Application.Run(ctx);
                    Log.I("blank: thread end");
                }
                catch (Exception ex)
                {
                    Log.I("blank: EXCEPTION " + ex);
                }
                finally
                {
                    Alive = false;
                    RestoreAll();
                    try { if (watch != null) watch.Dispose(); } catch { }
                    RaiseEnded();
                }
            }

            Image LoadCover()
            {
                if (Style != StyleCover) return null;
                if (string.IsNullOrEmpty(coverPath)) return null;
                try { return Image.FromFile(coverPath); }
                catch (Exception ex) { Log.I("cover load: " + ex.Message); return null; }
            }

            /// <summary>把每块支持 DDC 的屏背光写到 0；写不动的屏留给遮罩兜底。</summary>
            void DimAll()
            {
                try
                {
                    List<Brightness.Screen> scr = Brightness.Scan();
                    List<int> ori = new List<int>();
                    for (int i = 0; i < scr.Count; i++)
                    {
                        if (!scr[i].Ok) { Log.I("dim: screen" + i + " no ddc"); continue; }

                        // 恢复值：优先用当前实际亮度；当前已经是 0（上次被强杀没还原）
                        // 就退回到用户平时的亮度基线，绝不能记 0 当原值。
                        int restore = scr[i].Cur > 0 ? scr[i].Cur
                                    : (AppState.BriBase > 0 ? AppState.BriBase : 60);
                        if (scr[i].Cur > 0 && scr[i].Cur != AppState.BriBase)
                        {
                            AppState.BriBase = scr[i].Cur;
                            AppState.Save();
                        }

                        if (Brightness.Set(scr[i], 0))
                        {
                            lit.Add(scr[i]);
                            ori.Add(restore);
                            Log.I("dim: screen" + i + " " + restore + " -> 0");
                        }
                        else Log.I("dim: screen" + i + " set 0 failed");
                    }
                    originals.Clear();
                    originals.AddRange(ori);
                    if (originals.Count > 0) WriteDimFlag(originals);
                }
                catch (Exception ex) { Log.I("dim: " + ex.Message); }
            }

            void RestoreAll()
            {
                try
                {
                    for (int i = 0; i < lit.Count && i < originals.Count; i++)
                        Brightness.Set(lit[i], originals[i]);
                    Brightness.Release(lit);
                    lit.Clear();
                    if (originals.Count > 0) ClearDimFlag();
                }
                catch (Exception ex) { Log.I("dim restore: " + ex.Message); }
            }

            bool TryHotkey(IntPtr hwnd, out string label)
            {
                label = "";
                // 首选 Ctrl + Alt + P：跟 UU 远程被控端解除防窥的键一致，用惯了就不用改习惯。
                // 被别的软件占了就按顺序退让，四个都不行就只靠托盘 / 进程结束。
                uint ca = Native.MOD_CONTROL | Native.MOD_ALT;
                uint[] mods = new uint[] { ca, ca | Native.MOD_SHIFT, ca, ca };
                uint[] keys = new uint[] { 0x50 /* P */, 0x50 /* P */, Native.VK_Q, 0x79 /* F10 */ };
                string[] names = new string[] { "Ctrl + Alt + P", "Ctrl + Alt + Shift + P", "Ctrl + Alt + Q", "Ctrl + Alt + F10" };
                for (int i = 0; i < keys.Length; i++)
                {
                    if (Native.RegisterHotKey(hwnd, 0x5151 + i, mods[i], keys[i]))
                    {
                        hotkeyId = 0x5151 + i;
                        label = names[i];
                        return true;
                    }
                }
                return false;
            }

            /// <summary>
            /// 不依赖 RegisterHotKey 的按键轮询：Ctrl+Alt+P 常被别的软件先占掉（err=1409），
            /// 注册不上就按不了。这里直接读键状态，只要三个键同时按住、P 是新按下就退出。
            /// 只读状态、不装钩子，不会拖系统输入。
            /// </summary>
            void PollHotkey()
            {
                Native.SnapshotKeys(kCur);
                bool ctrl = kCur[0x11] || kCur[0xA2] || kCur[0xA3];
                bool alt = kCur[0x12] || kCur[0xA4] || kCur[0xA5];
                if (ctrl && alt)
                {
                    if (kCur[0x50] && !kPrev[0x50]) { Dismiss("keys P"); }
                    else if (kCur[0x51] && !kPrev[0x51]) { Dismiss("keys Q"); }
                    else if (kCur[0x79] && !kPrev[0x79]) { Dismiss("keys F10"); }
                }
                Array.Copy(kCur, kPrev, 256);
            }

            void OnFormClosed(object sender, FormClosedEventArgs e)
            {
                bool any = false;
                for (int i = 0; i < forms.Count; i++) if (!forms[i].IsDisposed) { any = true; break; }
                if (!any) CloseAll();
            }

            void WatchTick(object sender, EventArgs e)
            {
                try
                {
                    if (Volatile.Read(ref closeRequested) != 0) { CloseAll(); return; }

                    watchTicks++;

                    PollHotkey();
                    if (Volatile.Read(ref closeRequested) != 0) { CloseAll(); return; }

                    // 有些显示器被系统或别的软件重置亮度，定期重申一次
                    if (Style == StyleOff && (watchTicks % 50) == 0)
                    {
                        for (int i = 0; i < lit.Count; i++)
                            if (lit[i].Cur != 0) Brightness.Set(lit[i], 0);
                    }

                    if ((watchTicks % 36) == 0)
                    {
                        // 分辨率 / 显示器布局中途变了就把遮罩重新贴合，别在边上漏一条
                        Screen[] sc = Screen.AllScreens;
                        if (sc.Length == forms.Count)
                        {
                            for (int i = 0; i < forms.Count; i++)
                                if (forms[i].Bounds != sc[i].Bounds) forms[i].Bounds = sc[i].Bounds;
                        }
                        for (int i = 0; i < forms.Count; i++)
                            if (forms[i].IsHandleCreated) forms[i].Pin();
                    }

                    // 会话被锁：桌面已经换成锁屏界面，继续息屏没有意义
                    if (Native.IsSessionLocked()) { Dismiss("session locked"); return; }
                }
                catch (Exception ex)
                {
                    Log.I("blank: watch error " + ex.Message);
                    Dismiss("watch error");
                }
            }

            internal void Dismiss(string reason)
            {
                if (Interlocked.Exchange(ref closeRequested, 1) == 1) return;
                Log.I("blank: dismiss (" + reason + ")");
                Post(CloseAll);
            }

            void Post(Action a)
            {
                try
                {
                    IntPtr h = sink != null && sink.IsHandleCreated ? sink.Handle : IntPtr.Zero;
                    if (h != IntPtr.Zero) { sink.BeginInvoke(a); return; }
                }
                catch { }
                try { CloseAll(); } catch { }
            }

            void CloseAll()
            {
                try { if (hotkeyOk && sink != null && sink.IsHandleCreated) Native.UnregisterHotKey(sink.Handle, hotkeyId); }
                catch { }
                for (int i = 0; i < forms.Count; i++)
                {
                    try { if (!forms[i].IsDisposed) forms[i].Close(); } catch { }
                }
                try { if (ctx != null) ctx.ExitThread(); } catch { }
            }

            public void RequestClose()
            {
                Dismiss("requested");
            }
        }

        // ------------------------------------------------------------------

        /// <summary>只用来接退出热键的隐形窗。</summary>
        sealed class HotkeySink : Form
        {
            readonly Session session;
            public HotkeySink(Session s)
            {
                session = s;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(-4000, -4000, 1, 1);
                ShowInTaskbar = false;
                Opacity = 0;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
                    cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                    return cp;
                }
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY)
                {
                    session.Dismiss("hotkey");
                    return;
                }
                base.WndProc(ref m);
            }
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// 全屏遮罩。纯 #000、无任何文字、不进屏幕捕获、鼠标穿透（远程的点击要落到真实桌面）。
        /// 刻意不用分层窗口：分层 + alpha 在不同机器上会显出半透明灰块，
        /// 这里要的是显示器上真实的黑，所以走普通不透明窗 + WS_EX_TRANSPARENT。
        /// </summary>
        sealed class OverlayForm : Form
        {
            readonly Session session;
            readonly Image cover;

            public OverlayForm(Session s, Rectangle bounds, Image cover)
            {
                session = s;
                this.cover = cover;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                BackColor = Color.Black;
                ShowInTaskbar = false;
                TopMost = true;
                MinimizeBox = false;
                MaximizeBox = false;
                ControlBox = false;
                DoubleBuffered = true;
                SetStyle(ControlStyles.Opaque, true);
                SetStyle(ControlStyles.UserPaint, true);
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x00000020;   // WS_EX_TRANSPARENT（命中测试穿透）
                    cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                    cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
                    return cp;
                }
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            [DllImport("user32.dll")]
            static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

            static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
            const uint SWP_SHOWWINDOW = 0x0040;

            internal void Pin()
            {
                try
                {
                    SetWindowPos(Handle, HWND_TOPMOST, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height, SWP_SHOWWINDOW);
                    if (!NoWda) Native.ExcludeFromCapture(Handle);
                }
                catch { }
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                Pin();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Color.Black);
                if (cover == null) return;
                try
                {
                    // 铺满整屏，居中裁切，不留边
                    float sw = (float)ClientSize.Width / cover.Width;
                    float sh = (float)ClientSize.Height / cover.Height;
                    float sc = Math.Max(sw, sh);
                    float w = cover.Width * sc, h = cover.Height * sc;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(cover, (ClientSize.Width - w) / 2f, (ClientSize.Height - h) / 2f, w, h);
                }
                catch { }
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                base.OnFormClosing(e);
            }
        }
    }
}
