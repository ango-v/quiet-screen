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
    /// 3) 热键全靠一个独立的息屏线程：主界面即使卡死，它仍能自己响应热键退出；
    ///    熄屏后为了防止鼠标碰一下就亮，才临时挂一个低级鼠标钩子（只在守屏那段时间有效，
    ///    会话一结束立刻卸掉），回调里只做判定、不干重活。
    ///
    /// 三种形态：
    ///   熄屏 —— 请系统关闭显示器（和显示器空闲自动关闭同一套机制），背光真正熄灭；
    ///           关屏后进入守屏：鼠标移动/单击不唤醒（事件被吞掉），左键双击或按键盘任意键才亮屏。
    ///           系统没关掉就退到纯黑遮罩兜底。
    ///   黑屏 —— 全屏纯 #000 遮罩，遮罩不进屏幕捕获，远程端看到的是真实桌面；
    ///   图屏 —— 遮罩上铺一张自定义图（读配置里的背景图），其余同黑屏。
    /// </summary>
    static class Blanker
    {
        public const int StyleOff = 0;     // 熄屏：请系统关闭显示器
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

            // 退出通道要多，任何一条活着就退得出来
            IntPtr llHook = IntPtr.Zero;
            Native.LowLevelProc llProc;
            int escCount;
            DateTime escStamp = DateTime.MinValue;
            int rbtnTicks;

            // 熄屏（系统级关屏）状态
            bool overlayShown;
            bool monitorOffSent;
            int monitorBusy;
            DateTime monitorOffAt = DateTime.MinValue;
            bool displayWentOff;            // 收到过「显示器已关」的回报
            IntPtr powerNotify = IntPtr.Zero;
            System.Windows.Forms.Timer offTimer;

            // 守屏：系统关屏后，物理鼠标移动/单击不再把屏幕点亮，要双击左键（或按键盘任意键）才醒。
            // 系统层没法屏蔽「输入唤醒显示器」，所以做法是：屏幕上预先盖一层纯黑遮罩（被碰醒的
            // 一瞬间看到的也是黑），鼠标事件在低级钩子里吞掉、并识别双击；被意外点亮就立刻再关回去。
            bool guarded;
            IntPtr llMouseHook = IntPtr.Zero;
            Native.LowLevelProc llMouseProc;
            uint lastClickTime;             // 鼠标事件自带的时刻（不是收到处理的时刻：线程可能正卡在关屏调用上）
            int lastClickX, lastClickY;
            bool lastClickSeen;
            DateTime lastWakeAt = DateTime.MinValue;
            int wakeSuppressed;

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
                    InstallHook();

                    // 不再写显示器亮度：那块屏亮度归零会直接进 DPMS 深睡，
                    // DDC 断链以后软件叫不醒，只能人去按电源键。
                    // 熄屏 = 请系统关闭显示器（和显示器空闲自动关闭是同一套机制），
                    // 背光真正熄灭；关屏后进入守屏（见 EnterGuard）：鼠标碰不亮，双击或按键才醒。
                    if (Style == StyleOff)
                    {
                        try
                        {
                            Guid g = Native.GUID_CONSOLE_DISPLAY_STATE;
                            powerNotify = Native.RegisterPowerSettingNotification(sink.Handle, ref g, 0);
                            Log.I("blank: display notify=" + powerNotify);
                        }
                        catch (Exception ex) { Log.I("blank: display notify err " + ex.Message); }

                        // 先把纯黑遮罩盖好，再去关屏：等「显示器已关」的回报回来时不再临时建窗。
                        // 面板刚灭那一瞬间建最顶层窗口，系统有时会顺手又把显示器点亮——多闪一下还得多关一次。
                        // 顺带：关屏指令下去到面板真灭有一秒多，这段时间屏幕上已经是黑的，不露桌面。
                        ShowOverlay();

                        // 稍等一下再关：让主界面隐藏、窗口让位先落地，免得刚关又被打扰
                        offTimer = new System.Windows.Forms.Timer();
                        offTimer.Interval = 350;
                        offTimer.Tick += delegate
                        {
                            offTimer.Stop();
                            monitorOffAt = DateTime.UtcNow;
                            monitorOffSent = true;
                            Log.I("blank: monitor off requested");
                            MonitorOffBg();
                        };
                        offTimer.Start();
                    }
                    else
                    {
                        ShowOverlay();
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
                    guarded = false;
                    try { if (llMouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(llMouseHook); } catch { }
                    llMouseHook = IntPtr.Zero;
                    try { if (llHook != IntPtr.Zero) Native.UnhookWindowsHookEx(llHook); } catch { }
                    llHook = IntPtr.Zero;
                    try { if (powerNotify != IntPtr.Zero) Native.UnregisterPowerSettingNotification(powerNotify); } catch { }
                    powerNotify = IntPtr.Zero;
                    try { if (offTimer != null) { offTimer.Stop(); offTimer.Dispose(); offTimer = null; } } catch { }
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

            /// <summary>铺全屏纯黑遮罩（黑屏 / 图屏；熄屏关不掉显示器时的兜底）。</summary>
            void ShowOverlay()
            {
                if (overlayShown) return;
                overlayShown = true;
                Screen[] screens = Screen.AllScreens;
                Image img = LoadCover();
                for (int i = 0; i < screens.Length; i++)
                {
                    OverlayForm f = new OverlayForm(this, screens[i].Bounds, img);
                    f.FormClosed += OnFormClosed;
                    forms.Add(f);
                }
                for (int i = 0; i < forms.Count; i++) forms[i].Show();
            }

            /// <summary>系统报告的显示器开关状态：0 = 已关，1 = 亮着。</summary>
            internal void OnDisplayState(int state)
            {
                if (Volatile.Read(ref closeRequested) != 0) return;   // 会话正在收尾，别再理
                if (state == 0)
                {
                    if (!displayWentOff) Log.I("blank: display off confirmed");
                    else if (guarded && lastWakeAt != DateTime.MinValue)
                        Log.I("blank: guard re-off confirmed (" + (int)(DateTime.UtcNow - lastWakeAt).TotalMilliseconds + "ms after wake notify)");
                    displayWentOff = true;
                    if (Style == StyleOff) EnterGuard();
                }
                else if (state == 1)
                {
                    if (guarded)
                    {
                        // 显示器被意外弄亮了（鼠标碰了一下、别的程序要求显示等）：马上再关回去。
                        // 关屏放到后台线程做，这里不能卡：键鼠钩子还等着在这个线程上处理双击。
                        wakeSuppressed++;
                        lastWakeAt = DateTime.UtcNow;
                        MonitorOffBg();
                        Log.I("blank: guarded wake -> off again #" + wakeSuppressed);
                        return;
                    }
                    // 注册时系统会先报一次当前状态（亮着），那不算唤醒；只有「关过之后再亮」才算
                    if (displayWentOff && !overlayShown) Dismiss("display on");
                }
            }

            /// <summary>
            /// 请系统关屏。SendMessage 会一直卡到面板真的灭下去（这台笔记本上要 1.5 秒左右），
            /// 所以丢到单独的后台线程去做。会话线程得空着——键鼠钩子要在它上面跑，
            /// 被碰醒那一瞬间，第二下点击要立刻轮到处理，不然双击就认不出来了。
            /// </summary>
            void MonitorOffBg()
            {
                if (Interlocked.CompareExchange(ref monitorBusy, 1, 0) != 0) return;   // 已经有一刀在路上
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        NativeWindow w = new NativeWindow();
                        w.CreateHandle(new CreateParams());
                        Native.MonitorOff(w.Handle);
                        w.DestroyHandle();
                    }
                    catch { }
                    finally { Interlocked.Exchange(ref monitorBusy, 0); }
                });
                t.IsBackground = true;
                t.Name = "QuietScreen.MonOff";
                t.Start();
            }

            /// <summary>屏幕真关掉后进入守屏：装上鼠标钩子，鼠标不再能把屏幕碰亮（黑遮罩在开屏时就已盖好）。</summary>
            void EnterGuard()
            {
                if (guarded || Volatile.Read(ref closeRequested) != 0) return;
                guarded = true;
                try
                {
                    llMouseProc = MouseHookCallback;
                    llMouseHook = Native.SetWindowsHookEx(14 /* WH_MOUSE_LL */, llMouseProc,
                                                          Native.GetModuleHandle(null), 0);
                    Log.I("blank: guard on, mouse hook=" + llMouseHook + " err=" + Marshal.GetLastWin32Error());
                }
                catch (Exception ex) { Log.I("blank: guard hook err " + ex.Message); }
            }

            /// <summary>从守屏里醒过来：撤掉拦截、补一次输入把显示器带亮、结束这次息屏。</summary>
            void WakeFromGuard(string reason)
            {
                if (!guarded) return;
                guarded = false;
                Log.I("blank: wake by " + reason + " (suppressed " + wakeSuppressed + ")");
                // 触发唤醒的点击/按键可能已经被钩子吞掉了，系统没看到输入：补一次合成输入确保背光回来。
                // 不能在这个钩子回调里直接送（SendInput 会等同线程的钩子回调返回，平白卡一秒），
                // 丢到消息循环里去做，顺序是先补输入、再收尾。
                Post(WakeInput);
                Dismiss(reason);
                // 醒之前可能正有一刀关屏在路上（后台线程发出去的）：等它落地再把显示器叫回来，
                // 否则「刚亮又被那一刀灭掉」。收尾之后会话线程就退了，这里用线程池接着等。
                ThreadPool.QueueUserWorkItem(delegate
                {
                    for (int i = 0; i < 80 && Volatile.Read(ref monitorBusy) != 0; i++) Thread.Sleep(40);
                    Thread.Sleep(120);
                    WakeInput();
                    Thread.Sleep(160);
                    WakeInput();
                });
            }

            static void WakeInput()
            {
                try
                {
                    Native.mouse_event(Native.MOUSEEVENTF_MOVE, 1, 0, 0, UIntPtr.Zero);
                    Native.mouse_event(Native.MOUSEEVENTF_MOVE, -1, 0, 0, UIntPtr.Zero);
                }
                catch { }
            }

            /// <summary>守屏期间的鼠标钩子：鼠标事件全部吞掉，只认「左键双击」当唤醒。</summary>
            IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
            {
                try
                {
                    if (nCode >= 0 && guarded)
                    {
                        // 不再按「注入/物理」挑：有些笔记本触摸板、手柄鼠标模式的驱动发出来的也是注入标记，
                        // 挑错了就把本人当远程放过去——屏幕被碰亮、双击也认不出来。守屏期间一律按本人处理。
                        int msg = wParam.ToInt32();
                        if (msg == 0x0201)                       // WM_LBUTTONDOWN
                        {
                            int x = Marshal.ReadInt32(lParam, 0);
                            int y = Marshal.ReadInt32(lParam, 4);
                            // 双击间隔按事件自带的时刻算（MSLLHOOKSTRUCT.time），不按收到处理的时刻
                            uint t = unchecked((uint)Marshal.ReadInt32(lParam, 16));
                            uint gap = unchecked(t - lastClickTime);
                            bool near = Math.Abs(x - lastClickX) <= 40 && Math.Abs(y - lastClickY) <= 40;
                            bool quick = lastClickSeen && gap <= (uint)Native.GetDoubleClickTime();
                            lastClickTime = t; lastClickX = x; lastClickY = y; lastClickSeen = true;
                            int flags = Marshal.ReadInt32(lParam, 12);
                            Log.I("blank: guard click " + x + "," + y + " gap=" + gap + "ms near=" + near + " quick=" + quick + " flags=" + flags);
                            if (quick && near)
                            {
                                WakeFromGuard("double click");
                                return (IntPtr)1;
                            }
                        }
                        return (IntPtr)1;                        // 其余鼠标事件一律不给系统
                    }
                }
                catch { }
                return Native.CallNextHookEx(llMouseHook, nCode, wParam, lParam);
            }

            /// <summary>写显示器亮度这条能力已经停用，留着空壳只为不改动周边代码。</summary>
            void DimAll()
            {
                Log.I("dim: disabled");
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

            /// <summary>
            /// 低级键盘钩子：不管热键有没有被别人注册走，按键都从这儿过一遍。
            /// 这是退出最硬的一条路，轮询、钩子、右键长按、Esc 三连同时兜着。
            /// </summary>
            void InstallHook()
            {
                try
                {
                    llProc = HookCallback;
                    llHook = Native.SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, llProc,
                                                     Native.GetModuleHandle(null), 0);
                    Log.I("blank: ll hook=" + llHook + " err=" + Marshal.GetLastWin32Error());
                }
                catch (Exception ex) { Log.I("blank: hook err " + ex.Message); }
            }

            IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
            {
                try
                {
                    if (nCode >= 0)
                    {
                        int msg = wParam.ToInt32();
                        if (msg == 0x0100 || msg == 0x0104)   // WM_KEYDOWN / WM_SYSKEYDOWN
                        {
                            int vk = Marshal.ReadInt32(lParam);
                            if (guarded)
                            {
                                // 守屏期间：按键盘任意键 = 明确想醒（键盘本来就能唤醒显示器）
                                WakeFromGuard("key 0x" + vk.ToString("X2"));
                                return Native.CallNextHookEx(llHook, nCode, wParam, lParam);
                            }
                            if (vk == 0x50)                    // P
                            {
                                bool ctrl = (Native.GetAsyncKeyState(0x11) & 0x8000) != 0
                                         || (Native.GetAsyncKeyState(0xA2) & 0x8000) != 0
                                         || (Native.GetAsyncKeyState(0xA3) & 0x8000) != 0;
                                bool alt = (Native.GetAsyncKeyState(0x12) & 0x8000) != 0
                                        || (Native.GetAsyncKeyState(0xA4) & 0x8000) != 0
                                        || (Native.GetAsyncKeyState(0xA5) & 0x8000) != 0;
                                if (ctrl && alt) Dismiss("hook Ctrl+Alt+P");
                            }
                            else if (vk == 0x1B)               // Esc
                            {
                                if ((DateTime.UtcNow - escStamp).TotalSeconds > 1.5) escCount = 0;
                                escCount++;
                                escStamp = DateTime.UtcNow;
                                if (escCount >= 3) { escCount = 0; Dismiss("hook Esc x3"); }
                            }
                        }
                    }
                }
                catch { }
                return Native.CallNextHookEx(llHook, nCode, wParam, lParam);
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

                    // 请系统关屏后 3 秒还没收到「显示器已关」的回报：改用全屏纯黑兜底，
                    // 别让桌面上真东西露在外面。
                    if (Style == StyleOff && !overlayShown && monitorOffSent && !displayWentOff
                        && (DateTime.UtcNow - monitorOffAt).TotalSeconds > 3.0)
                    {
                        Log.I("blank: monitor off not confirmed -> overlay");
                        ShowOverlay();
                    }

                    // 人在机器前、或者远程连进来，右键按住两秒一定退得出来
                    bool rbtn = (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;
                    if (rbtn)
                    {
                        rbtnTicks++;
                        if (rbtnTicks >= 33) { rbtnTicks = 0; Dismiss("hold right button"); }
                    }
                    else rbtnTicks = 0;
                    if (Volatile.Read(ref closeRequested) != 0) { CloseAll(); return; }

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
                guarded = false;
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
                if (m.Msg == Native.WM_POWERBROADCAST && m.WParam.ToInt32() == Native.PBT_POWERSETTINGCHANGE)
                {
                    int st = Native.ReadDisplayState(m.LParam);
                    if (st >= 0) session.OnDisplayState(st);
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
