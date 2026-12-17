using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>
    /// 黑屏遮罩。运行在独立线程上，拥有自己的消息循环：
    /// 1) 主界面线程即使卡死，遮罩线程仍能自己响应输入并退出；
    /// 2) 进程结束（崩溃 / 被杀）时窗口随进程销毁，绝不会把屏幕永久留在黑色；
    /// 3) 不使用任何全局输入钩子 —— 只用 GetAsyncKeyState / GetCursorPos 轮询。
    ///    钩子超时会拖死整个系统的输入队列，这正是"黑屏后只能强制重启"的典型成因。
    /// </summary>
    static class Blanker
    {
        static Session current;

        public static bool Active { get { Session s = current; return s != null && s.Alive; } }

        /// <summary>当前是否处于"远程防窥"模式。</summary>
        public static bool Privacy { get { Session s = current; return s != null && s.Alive && s.Privacy; } }

        /// <summary>本次防窥实际用上的退出热键文案（注册失败时为空）。</summary>
        public static volatile string ExitLabel = "Ctrl + Alt + Q";

        /// <summary>遮罩结束（无论何种原因）时触发，回调可能不在 UI 线程。</summary>
        public static event EventHandler Ended;

        public static void Start(bool lockStation) { Start(lockStation, false); }

        /// <summary>
        /// privacy = 远程防窥：本机屏幕全黑、不锁屏，遮罩对屏幕捕获隐形
        /// （SetWindowDisplayAffinity / WDA_EXCLUDEFROMCAPTURE），远程端看到的仍是真实桌面，
        /// 可以照常操作；本机屏幕上只剩一块黑，站着的人看不到任何内容。
        /// </summary>
        public static void Start(bool lockStation, bool privacy)
        {
            if (Active) return;
            Session s = new Session(lockStation, privacy);
            current = s;
            Thread t = new Thread(s.Run);
            t.IsBackground = true;
            t.Name = privacy ? "QuietScreen.Privacy" : "QuietScreen.Blank";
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

        // ------------------------------------------------------------------

        sealed class Session
        {
            public volatile bool Alive = true;
            readonly bool lockStation;
            readonly bool privacy;
            readonly List<OverlayForm> forms = new List<OverlayForm>();
            ApplicationContext ctx;
            System.Windows.Forms.Timer watch;
            DateTime started;
            Point startCursor;
            bool armed;
            int closeRequested;
            bool wasLocked;
            int watchTicks;
            bool hotkeyOk;
            int hotkeyId = 0x5151;
            internal volatile bool everActivated;
            readonly bool[] prevKeys = new bool[256];
            readonly bool[] curKeys = new bool[256];

            public Session(bool lockStation, bool privacy) { this.lockStation = lockStation; this.privacy = privacy; }

            public bool LockStation { get { return lockStation; } }
            public bool Privacy { get { return privacy; } }
            public int HotkeyId { get { return hotkeyId; } }

            public void Run()
            {
                try
                {
                    Log.I((privacy ? "privacy: start" : "blackout: start") + " (lockStation=" + lockStation + ")");
                    ctx = new ApplicationContext();

                    Screen[] screens = Screen.AllScreens;
                    for (int i = 0; i < screens.Length; i++)
                    {
                        OverlayForm f = new OverlayForm(this, i == 0, screens[i].Bounds);
                        f.FormClosed += OnFormClosed;
                        forms.Add(f);
                    }
                    forms[0].Show();
                    for (int i = 1; i < forms.Count; i++) forms[i].Show();

                    if (privacy)
                    {
                        // 关键：把每一块遮罩都设为"只出现在物理屏、不进入任何屏幕捕获"
                        for (int i = 0; i < forms.Count; i++)
                        {
                            bool ok = Native.ExcludeFromCapture(forms[i].Handle);
                            Log.I("privacy: exclude-from-capture screen" + i + " = " + ok);
                        }
                        // 本地退出热键：别的软件可能已经占用了某个组合，逐个退让。
                        try
                        {
                            string label;
                            hotkeyOk = TryHotkey(forms[0].Handle, out label);
                            ExitLabel = hotkeyOk ? label : "";
                            Log.I("privacy: hotkey " + (hotkeyOk ? label : "none") + " err=" + Marshal.GetLastWin32Error());
                        }
                        catch { }

                        // 注意：这里刻意【不】给显示器断电。
                        // 显示器一旦进入待机，桌面输出管线就停了，远程端抓到的也会是黑屏
                        // —— 那就变成了"谁都看不见"，跟防窥的目的正相反。
                        // 所以防窥 = 显示器保持点亮 + 逐像素黑遮罩（遮罩不进捕获）：
                        // 本机看到的是全黑，远程端拿到的是真实桌面。
                    }

                    started = DateTime.UtcNow;
                    if (!privacy)
                    {
                        try { forms[0].Activate(); } catch { }
                    }

                    watch = new System.Windows.Forms.Timer();
                    watch.Interval = 55;
                    watch.Tick += WatchTick;
                    watch.Start();

                    // 安全兜底：极端情况（比如窗口落在某个永不结束的全屏程序上）最长 8 小时自动退出
                    System.Windows.Forms.Timer cap = new System.Windows.Forms.Timer();
                    cap.Interval = 1800000;   // 30 分钟
                    cap.Tick += delegate
                    {
                        if ((DateTime.UtcNow - started).TotalHours > 8.0)
                        {
                            Log.I("blackout: 8h cap -> close");
                            RequestClose();
                        }
                    };
                    cap.Start();

                    Application.Run(ctx);
                    Log.I("blackout: thread end");
                }
                catch (Exception ex)
                {
                    Log.I("blackout: EXCEPTION " + ex);
                }
                finally
                {
                    Alive = false;
                    try { if (watch != null) watch.Dispose(); } catch { }
                    RaiseEnded();
                }
            }

            /// <summary>依次尝试几个退出热键，返回第一个注册成功的。</summary>
            bool TryHotkey(IntPtr hwnd, out string label)
            {
                label = "";
                uint[] mods = new uint[]
                {
                    Native.MOD_CONTROL | Native.MOD_ALT,
                    Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT,
                    Native.MOD_CONTROL | Native.MOD_ALT
                };
                uint[] keys = new uint[] { Native.VK_Q, Native.VK_Q, 0x79 /* F10 */ };
                string[] names = new string[] { "Ctrl + Alt + Q", "Ctrl + Alt + Shift + Q", "Ctrl + Alt + F10" };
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

            void OnFormClosed(object sender, FormClosedEventArgs e)            {
                bool any = false;
                for (int i = 0; i < forms.Count; i++) if (!forms[i].IsDisposed) { any = true; break; }
                if (!any) CloseAll();
            }

            void WatchTick(object sender, EventArgs e)
            {
                try
                {
                    if (Volatile.Read(ref closeRequested) != 0) { CloseAll(); return; }

                    if (privacy)
                    {
                        // 防窥模式不响应任何键鼠：远程端的操作必须原样落到桌面上，否则一动鼠标就破了。
                        // 只保留三件事：定期重申"不进捕获"、会话被锁则退出、8 小时硬上限（在另一个计时器里）。
                        watchTicks++;
                        if ((watchTicks % 36) == 0)
                        {
                            // 分辨率 / 显示器布局中途变了就把遮罩重新贴合，别在边上漏一条
                            Screen[] sc = Screen.AllScreens;
                            if (sc.Length == forms.Count)
                            {
                                for (int i = 0; i < forms.Count; i++)
                                {
                                    if (forms[i].Bounds != sc[i].Bounds) forms[i].Bounds = sc[i].Bounds;
                                }
                            }
                            for (int i = 0; i < forms.Count; i++)
                                if (forms[i].IsHandleCreated) Native.ExcludeFromCapture(forms[i].Handle);
                        }
                        if (Native.IsSessionLocked()) { Dismiss("session locked"); return; }
                        return;
                    }

                    if (!armed)
                    {
                        if ((DateTime.UtcNow - started).TotalMilliseconds > 420)
                        {
                            armed = true;
                            Native.POINT np;
                            if (Native.GetCursorPos(out np)) startCursor = new Point(np.X, np.Y);
                            Native.SnapshotKeys(prevKeys);   // 记下"此刻已经按着"的键，不算用户操作
                        }
                        return;
                    }

                    // 会话被解锁：立刻收掉遮罩，保证输入密码后一定回到桌面
                    bool locked = Native.IsSessionLocked();
                    if (locked) wasLocked = true;
                    else if (wasLocked) { Dismiss("session unlocked"); return; }

                    // 鼠标位移（超过 7px）
                    Native.POINT cp;
                    if (Native.GetCursorPos(out cp))
                    {
                        int dx = cp.X - startCursor.X;
                        int dy = cp.Y - startCursor.Y;
                        if (dx * dx + dy * dy > 49) { Dismiss("mouse move"); return; }
                    }

                    // 任一按键/鼠标键的"新按下"（只看状态变化，避免幽灵键值导致误判）
                    Native.SnapshotKeys(curKeys);
                    for (int vk = 1; vk < 255; vk++)
                    {
                        if (curKeys[vk] && !prevKeys[vk]) { Dismiss("input vk=" + vk); return; }
                        prevKeys[vk] = curKeys[vk];
                    }
                }
                catch (Exception ex)
                {
                    Log.I("blackout: watch error " + ex.Message);
                    Dismiss("watch error");   // 任何异常都优先恢复屏幕
                }
            }

            /// <summary>失去前台（锁屏 / Ctrl+Alt+Del / UAC）时判断是否要继续保持黑屏。</summary>
            internal void NotifyDeactivated()
            {
                if (!everActivated) return;   // 从未真正拿到前台：忽略，交给输入轮询兜底
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 520;
                t.Tick += delegate
                {
                    t.Stop(); t.Dispose();
                    if (Volatile.Read(ref closeRequested) != 0) return;
                    if (Native.IsSessionLocked()) { wasLocked = true; return; }   // 已锁屏：保留遮罩（本来就看不见），解锁时会收
                    Dismiss("lost foreground");
                };
                t.Start();
            }

            internal void Dismiss(string reason)
            {
                if (Interlocked.Exchange(ref closeRequested, 1) == 1) return;
                Log.I("blackout: dismiss (" + reason + ")");
                Post(CloseAll);
            }

            void Post(Action a)
            {
                try
                {
                    if (forms.Count > 0 && forms[0].IsHandleCreated)
                    {
                        forms[0].BeginInvoke(a);
                        return;
                    }
                }
                catch { }
                try { CloseAll(); } catch { }
            }

            void CloseAll()
            {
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

        sealed class OverlayForm : Form
        {
            readonly Session session;
            readonly bool isPrimary;
            bool shown;
            DateTime born = DateTime.UtcNow;

            public OverlayForm(Session s, bool primary, Rectangle bounds)
            {
                session = s;
                isPrimary = primary;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                BackColor = Color.Black;
                ShowInTaskbar = false;
                TopMost = true;
                MinimizeBox = false;
                MaximizeBox = false;
                ControlBox = false;
                KeyPreview = true;
                DoubleBuffered = true;
                SetStyle(ControlStyles.Opaque, true);
                SetStyle(ControlStyles.Selectable, true);

                // 注意：Form 的构造函数里就会读 CreateParams，那时 session 还未赋值。
                // 所以穿透/排除捕获的扩展样式必须在字段就绪后主动建一次句柄，才能真的生效。
                if (session.Privacy) { IntPtr h = Handle; }
            }

            /// <summary>防窥模式：鼠标穿透（远程的点击要落到真实桌面上）+ 不抢焦点。</summary>
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    Session s = session;
                    if (s != null && s.Privacy)
                    {
                        cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
                        cp.ExStyle |= 0x00000020;   // WS_EX_TRANSPARENT（命中测试穿透）
                        cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                        cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
                    }
                    return cp;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Color.Black);
                if (!isPrimary) return;
                try
                {
                    Color hint = session.Privacy ? Color.FromArgb(46, 46, 52) : Color.FromArgb(24, 24, 27);
                    string text = session.Privacy
                        ? "远程防窥中　本机屏幕已隐藏，远程端可继续操作\r\n点右下角胶囊" + (Blanker.ExitLabel.Length > 0 ? "或按 " + Blanker.ExitLabel + " " : "") + "结束"
                        : "屏幕已静默　移动鼠标或按任意键即可恢复";
                    using (SolidBrush b = new SolidBrush(hint))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        e.Graphics.DrawString(text, Theme.Cjk(11f, false), b, ClientRectangle, sf);
                    }
                }
                catch { }
            }

            protected override bool ShowWithoutActivation { get { return !isPrimary || session.Privacy; } }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                shown = true;
                if (session.Privacy)
                {
                    // 完全不透明 + 穿透，光标保持可见（远程端要看得见指针）
                    try { SetLayeredWindowAttributes(Handle, 0, 255, 0x00000002); } catch { }
                    Native.ExcludeFromCapture(Handle);
                    return;
                }
                try { Cursor.Hide(); } catch { }
                if (isPrimary)
                {
                    try { Activate(); } catch { }
                    try { SetForegroundWindow(Handle); } catch { }
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY && session.Privacy)
                {
                    session.Dismiss("hotkey ctrl+alt+q");
                    return;
                }
                base.WndProc(ref m);
            }

            [DllImport("user32.dll")]
            static extern bool SetForegroundWindow(IntPtr hWnd);

            [DllImport("user32.dll", SetLastError = true)]
            static extern bool SetLayeredWindowAttributes(IntPtr hwnd, int crKey, byte bAlpha, int dwFlags);

            protected override void OnActivated(EventArgs e)
            {
                base.OnActivated(e);
                if (isPrimary) session.everActivated = true;
            }

            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                if (session.Privacy) return;      // 穿透窗口本来就不在前台，这条判断没有意义
                try { Cursor.Show(); } catch { }
                if (!isPrimary) return;
                // 刚出现时的焦点抖动不算
                if ((DateTime.UtcNow - born).TotalMilliseconds < 900) return;
                if (shown) session.NotifyDeactivated();
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (session.Privacy) return;
                session.Dismiss("key");
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (session.Privacy) return;
                session.Dismiss("click");
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                try { Cursor.Show(); } catch { }
                try { Native.UnregisterHotKey(Handle, session.HotkeyId); } catch { }
                base.OnFormClosing(e);
            }
        }
    }
}
