using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuietScreen
{
    public sealed partial class MainForm : Form
    {
        // ---------------- 状态 ----------------
        internal int mode;                 // 0 = 黑屏 / 1 = 关机
        internal float modeT;              // 动画用 0..1
        internal int afterMode;            // 0 = 到点锁屏 / 1 = 到点防窥
        internal float afterT;             // 动画用 0..1
        internal bool lockAfter { get { return afterMode == 0; } }
        internal bool running;
        internal bool dryRun;
        internal bool night;               // 深夜模式
        internal float nightT;             // 动画用 0..1

        DateTime deadline;
        int lastSec = -1;
        string statusOverride = "";
        string hintError;
        float hintErrT;
        float shakeT;
        float shakeOff;

        // ---------------- 动画 ----------------
        float btnPress;
        float hoverBtn, hoverClose, hoverMin, hoverSwitch, hoverSeg0, hoverSeg1, hoverTheme;
        float appear = 1f;
        int appearFrom;
        float spin;                        // 运行中的旋转指示

        // 过渡改成"按时间"跑（easeOutCubic），不再按帧做指数逼近：
        // 帧率波动不会让动画变慢，收尾也不会拖一条长尾巴。
        const double ModeMs = 260;
        const double AfterMs = 220;
        float modeFrom; DateTime modeStamp; bool modeAnim;
        float afterFrom; DateTime afterStamp; bool afterAnim;
        float themePop;                    // 昼夜按钮点下去的小弹动

        // ---------------- 布局（设备像素） ----------------
        internal RectangleF rIcon, rTitle, rTheme, rClose, rMin, rSeg, rCard, rPicker,
                            rHint, rLockText, rAfter, rBtn, rStatus;

        Timer uiTimer;
        Timer cdTimer;
        CountdownWindow cdWin;
        bool closingForReal;
        int wheelAccum;
        bool btnArmed;

        // 帧耗时统计（只有 --perf 才记账，正常运行时零开销）
        readonly System.Diagnostics.Stopwatch paintSw = new System.Diagnostics.Stopwatch();
        double paintAcc;
        int paintN;
        double paintMax;

        public MainForm()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            Text = "静屏 · 定时黑屏 / 定时关机";
            BackColor = Theme.Bg1;
            KeyPreview = true;
            DoubleBuffered = true;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            ClientSize = new Size(Dpi.I(420), Dpi.I(572));
            LayoutAll();

            dryRun = Program.DryRun;
            AppSettings.Load(this);
            modeT = mode;
            nightT = night ? 1f : 0f;
            Theme.Night = nightT;

            uiTimer = new Timer();
            uiTimer.Interval = 16;
            uiTimer.Tick += UiTick;
            uiTimer.Start();

            cdTimer = new Timer();
            cdTimer.Interval = 100;
            cdTimer.Tick += CdTick;
            cdTimer.Start();

            Blanker.Ended += BlankerEnded;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;
        }

        // ================= 生命周期 =================

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCorners();
        }

        void ApplyCorners()
        {
            try
            {
                int pref = Native.DWMWCP_ROUND;
                int hr = Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
                if (hr != 0) throw new Exception("no dwm rounding");
            }
            catch
            {
                try
                {
                    using (GraphicsPath p = Theme.Round(new RectangleF(0, 0, Width, Height), Dpi.F(18)))
                        Region = new Region(p);
                }
                catch { }
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            appearFrom = Top;
            Top = appearFrom + Dpi.I(18);
            appear = 0f;
            Invalidate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!closingForReal && e.CloseReason == CloseReason.UserClosing)
            {
                // 关闭即取消一切，绝不留后台悬挂
                CancelCountdown(false);
            }
            AppSettings.Save(this);
            base.OnFormClosing(e);
        }

        void OnSessionEnding(object s, SessionEndingEventArgs e)
        {
            AppSettings.Save(this);
        }

        void OnSessionSwitch(object s, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock ||
                e.Reason == SessionSwitchReason.SessionLogon)
            {
                if (!running) Power.KeepAwake(false);
                if (!Blanker.Active && statusOverride == "已进入黑屏")
                    statusOverride = "已恢复 · 黑屏结束";
                Invalidate();
            }
        }

        void BlankerEnded(object s, EventArgs e)
        {
            try
            {
                BeginInvoke((Action)delegate
                {
                    Power.HoldDisplay(false);
                    if (!running) Power.KeepAwake(false); else Power.KeepAwake(true);
                    if (cdWin != null) cdWin.Hide();
                    if (statusOverride.StartsWith("已进入黑屏")) statusOverride = "已恢复 · 黑屏结束";
                    else if (statusOverride.StartsWith("已进入防窥")) statusOverride = "已恢复 · 防窥结束";
                    Invalidate();
                });
            }
            catch { }
        }

        // ================= 计时 =================

        void UiTick(object s, EventArgs e)
        {
            bool dirty = false;

            float target = mode;
            if (modeAnim)
            {
                modeT = Timed(modeFrom, target, modeStamp, ModeMs);
                dirty = true;
                if (modeT == target) modeAnim = false;
            }
            else if (modeT != target) { modeT = target; dirty = true; }

            // 昼夜是即时切换的，这里只是把值对齐；观感交给图标的弹动
            float nt = night ? 1f : 0f;
            if (nightT != nt) { nightT = nt; dirty = true; }

            float at = afterMode;
            if (afterAnim)
            {
                afterT = Timed(afterFrom, at, afterStamp, AfterMs);
                dirty = true;
                if (afterT == at) afterAnim = false;
            }
            else if (afterT != at) { afterT = at; dirty = true; }

            dirty |= Approach(ref btnPress, 0f, 0.25f);
            dirty |= Approach(ref themePop, 0f, 0.16f);
            dirty |= Approach(ref hintErrT, hintError == null ? 0f : 1f, 0.16f);
            dirty |= Approach(ref hoverSeg0, Over(rSeg, 0) ? 1f : 0f, 0.3f);
            dirty |= Approach(ref hoverSeg1, Over(rSeg, 1) ? 1f : 0f, 0.3f);
            dirty |= Approach(ref hoverBtn, Over(rBtn, -1) ? 1f : 0f, 0.3f);
            dirty |= Approach(ref hoverSwitch, OverSwitch() ? 1f : 0f, 0.3f);
            dirty |= Approach(ref hoverClose, OverSmall(rClose) ? 1f : 0f, 0.3f);
            dirty |= Approach(ref hoverMin, OverSmall(rMin) ? 1f : 0f, 0.3f);
            dirty |= Approach(ref hoverTheme, OverSmall(rTheme) ? 1f : 0f, 0.3f);

            if (appear < 1f)
            {
                appear += (1f - appear) * 0.18f;
                if (appear > 0.995f) appear = 1f;
                Top = (int)Math.Round(appearFrom + (1 - appear) * Dpi.F(18));
                dirty = true;
            }

            if (shakeT > 0f)
            {
                shakeT -= 0.045f;
                if (shakeT < 0f) shakeT = 0f;
                shakeOff = (float)(Math.Sin(shakeT * 46) * 9 * shakeT * Dpi.S);
                dirty = true;
            }
            else shakeOff = 0f;

            if (running) { spin += 2.2f; if (spin > 360) spin -= 360; dirty = true; }

            dirty |= StepWheels();

            if (dirty) Invalidate();
        }

        void CdTick(object s, EventArgs e)
        {
            if (!running) return;
            double left = (deadline - DateTime.Now).TotalSeconds;
            int sec = (int)Math.Ceiling(left);
            if (sec <= 0) { FinishCountdown(); return; }
            if (sec != lastSec)
            {
                lastSec = sec;
                if (cdWin != null) cdWin.SetState(sec, mode);
                Invalidate();
            }
        }

        static bool Approach(ref float v, float target, float k)
        {
            if (Math.Abs(v - target) < 0.0015f) { if (v == target) return false; v = target; return true; }
            v += (target - v) * k;
            return true;
        }

        /// <summary>按经过时间推进的缓动（easeOutCubic）：起步利落、收尾平顺，与帧率无关。</summary>
        static float Timed(float from, float to, DateTime stamp, double ms)
        {
            double el = (DateTime.Now - stamp).TotalMilliseconds;
            float x = el <= 0 ? 0f : (float)Math.Min(1.0, el / ms);
            float u = 1f - x;
            return from + (to - from) * (1f - u * u * u);
        }

        void BeginModeAnim() { modeFrom = modeT; modeStamp = DateTime.Now; modeAnim = true; }
        void BeginAfterAnim() { afterFrom = afterT; afterStamp = DateTime.Now; afterAnim = true; }

        /// <summary>
        /// 两套内容（文字/图标）切换时的过渡：先淡出旧的，再淡入新的，并各带一点位移。
        /// 关键是同一时刻只画一套 —— 老的"两套各半透明叠在同一处"会糊成双影，看着又脏又卡。
        /// </summary>
        static void Crossfade(float t, out bool second, out int alpha, out float dy)
        {
            if (t < 0.5f)
            {
                float k = t * 2f;
                second = false;
                alpha = (int)(255f * (1f - k));
                dy = -Dpi.F(4) * k;
            }
            else
            {
                float k = (t - 0.5f) * 2f;
                second = true;
                alpha = (int)(255f * k);
                dy = Dpi.F(4) * (1f - k);
            }
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
        }

        // ================= 动作 =================

        internal int WheelValue(int c)
        {
            int n = WheelMax(c) + 1;
            int v = (int)Math.Round(wpos[c]) % n;
            if (v < 0) v += n;
            return v;
        }

        internal int TotalSeconds()
        {
            return WheelValue(0) * 3600 + WheelValue(1) * 60 + WheelValue(2);
        }

        void StartCountdown()
        {
            int total = TotalSeconds();
            if (total <= 0)
            {
                hintError = "时 · 分 · 秒 不能同时为 0";
                shakeT = 1f;
                Invalidate();
                return;
            }
            hintError = null;
            running = true;
            deadline = DateTime.Now.AddSeconds(total);
            lastSec = total;
            statusOverride = "";
            editCol = -1;
            Power.KeepAwake(true);
            EnsureCdWindow();
            cdWin.SetState(total, mode);
            cdWin.ShowNoActivate();
            Log.I("countdown: start " + total + "s mode=" + (mode == 0 ? "blackout" : "shutdown"));
            AppSettings.Save(this);
            Invalidate();
        }

        internal void CancelCountdown(bool userInitiated)
        {
            if (!running) return;
            running = false;
            if (cdWin != null) cdWin.Hide();
            Power.KeepAwake(false);
            statusOverride = userInitiated ? "已取消" : "";
            Log.I("countdown: cancel");
            Invalidate();
        }

        void FinishCountdown()
        {
            running = false;
            if (cdWin != null) cdWin.Hide();

            if (mode == 0)
            {
                if (lockAfter)
                {
                    statusOverride = "已进入黑屏";
                    Log.I("countdown: -> blackout (lock=true)");
                    Blanker.Start(true, false);

                    Timer t = new Timer();
                    t.Interval = 620;
                    t.Tick += delegate
                    {
                        t.Stop(); t.Dispose();
                        try
                        {
                            bool ok = Native.LockWorkStation();
                            Log.I("lock: " + ok);
                            if (!ok) statusOverride = "锁屏失败 · 已黑屏";
                        }
                        catch (Exception ex) { Log.I("lock error " + ex.Message); }
                        Invalidate();
                    };
                    t.Start();
                }
                else
                {
                    // 防窥：本机全黑 + 遮罩不进捕获，不锁屏，远程照常操作
                    statusOverride = "已进入防窥";
                    Log.I("countdown: -> privacy");
                    Power.HoldDisplay(true);   // 显示器必须保持点亮，否则远程也抓不到画面
                    Blanker.Start(false, true);

                    EnsureCdWindow();
                    cdWin.SetPrivacy();
                    cdWin.ShowNoActivate();
                }
            }
            else
            {
                statusOverride = "";
                DoShutdown();
            }
            Invalidate();
        }

        void DoShutdown()
        {
            if (dryRun)
            {
                statusOverride = "[测试模式] 已跳过关机";
                Log.I("shutdown: dry-run skipped");
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("shutdown.exe", "/s /t 0");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process p = Process.Start(psi);
                if (p != null)
                {
                    p.WaitForExit(5000);
                    Log.I("shutdown: exit=" + p.ExitCode);
                    if (p.HasExited && p.ExitCode != 0)
                        statusOverride = "关机命令被系统拒绝（" + p.ExitCode + "）";
                }
            }
            catch (Exception ex)
            {
                Log.I("shutdown: failed " + ex.Message);
                statusOverride = "关机失败：" + ex.Message;
            }
        }

        void EnsureCdWindow()
        {
            if (cdWin != null) return;
            cdWin = new CountdownWindow();
            cdWin.CancelRequested += delegate
            {
                if (Blanker.Privacy) { Blanker.Stop(); return; }
                CancelCountdown(true);
            };
        }

        internal string StatusText()
        {
            if (!string.IsNullOrEmpty(statusOverride)) return statusOverride;
            if (running)
            {
                TimeSpan t = deadline - DateTime.Now;
                if (t.TotalSeconds < 0) t = TimeSpan.Zero;
                return "剩余 " + ((int)t.TotalHours).ToString("00") + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") + " 后" + (mode == 0 ? "黑屏" : "关机");
            }
            return ReadyText(mode);
        }

        /// <summary>指定模式下的"就绪"文案，用于模式切换时的两行交叉过渡。</summary>
        internal string ReadyText(int m)
        {
            if (m == 0) return "就绪 · 黑屏模式" + (lockAfter ? " · 将锁定系统" : " · 防窥，远程可继续操作");
            return "就绪 · 关机模式";
        }

        void FlashError(string msg)
        {
            hintError = msg;
            shakeT = 1f;
            Invalidate();
        }

        // ================= 绘制 =================

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            bool perf = Program.PerfLog;
            if (perf) paintSw.Restart();

            // 昼夜不做过场：亮底与暗底无论怎样叠化，中途都会灰成一片、字也糊。
            // 换成即时切换 + 图标弹一下，干净利落，也是系统级主题切换的常规做法。
            PaintBody(g);

            if (perf)
            {
                double ms = paintSw.Elapsed.TotalMilliseconds;
                paintAcc += ms;
                if (ms > paintMax) paintMax = ms;
                if (++paintN >= 40)
                {
                    Log.I("perf: paint avg=" + (paintAcc / paintN).ToString("0.0") + "ms max=" + paintMax.ToString("0.0") + "ms");
                    paintAcc = 0; paintN = 0; paintMax = 0;
                }
            }
        }

        void PaintBody(Graphics g)
        {
            Theme.Smooth(g);
            Theme.Night = nightT;

            Color ac1 = Theme.Mix(Theme.Indigo1, Theme.Amber1, modeT);
            Color ac2 = Theme.Mix(Theme.Indigo2, Theme.Amber2, modeT);

            RectangleF full = new RectangleF(0, 0, ClientSize.Width, ClientSize.Height);

            // 静止部分（背景渐变 + 两团柔光 + 分段底槽 + 卡片）烘成一张位图，每帧只贴图。
            // 抖动/主题过渡这些少数画面才走实时绘制。
            bool shake = Math.Abs(shakeOff) > 0.4f;
            if (shake)
            {
                DrawBackdrop(g, ac1, ac2, full);
                DrawSegTrack(g);
                DrawCard(g);
            }
            else
            {
                EnsureBgCache(ac1, ac2);
                g.DrawImageUnscaled(bgCache, 0, 0);
            }

            DrawHeader(g, ac1, ac2);
            DrawSegThumb(g);
            DrawWheels(g, ac1, ac2);
            DrawHint(g);
            DrawLockRow(g, ac1, ac2);
            DrawButton(g, ac1, ac2);
            DrawStatus(g, ac1);
            DrawWindowButtons(g);
        }

        // ================= 背景缓存 =================

        Bitmap bgCache;
        float bgCacheNight = -2f;
        float bgCacheMode = -2f;
        Size bgCacheSize;

        void DrawBackdrop(Graphics g, Color ac1, Color ac2, RectangleF full)
        {
            using (LinearGradientBrush bg = new LinearGradientBrush(full, Theme.Bg1, Theme.Bg2, 90f))
                g.FillRectangle(bg, full);

            // 氛围光（日间保持原样；深夜大幅收敛，暗底上只留一点色温，不然会糊成脏雾）
            Theme.Glow(g, new RectangleF(-Dpi.F(110), -Dpi.F(130), Dpi.F(380), Dpi.F(380)), ac1,
                (int)(26 * (1 - 0.72 * nightT)));
            Theme.Glow(g, new RectangleF(ClientSize.Width - Dpi.F(230), ClientSize.Height - Dpi.F(210),
                                         Dpi.F(360), Dpi.F(360)), ac2, (int)(16 * (1 - 0.70 * nightT)));
        }

        void EnsureBgCache(Color ac1, Color ac2)
        {
            bool need = bgCache == null || bgCacheSize != ClientSize
                        || Math.Abs(bgCacheNight - nightT) > 0.03f
                        || Math.Abs(bgCacheMode - modeT) > 0.03f;
            if (!need) return;

            if (bgCache == null || bgCacheSize != ClientSize)
            {
                if (bgCache != null) bgCache.Dispose();
                bgCache = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
                bgCacheSize = ClientSize;
                bgCacheNight = -2f;
                bgCacheMode = -2f;
            }

            using (Graphics cg = Graphics.FromImage(bgCache))
            {
                Theme.Smooth(cg);
                DrawBackdrop(cg, ac1, ac2, new RectangleF(0, 0, ClientSize.Width, ClientSize.Height));
                DrawSegTrack(cg);
                DrawCard(cg);
            }
            bgCacheNight = nightT;
            bgCacheMode = modeT;
        }

        void DrawHeader(Graphics g, Color ac1, Color ac2)
        {
            RectangleF r = rIcon;
            Theme.Shadow(g, new RectangleF(r.X, r.Y, r.Width, r.Height), Dpi.F(10), 40, Dpi.F(3));
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), ac1, ac2, 55f))
            using (GraphicsPath p = Theme.Round(r, Dpi.F(10)))
                g.FillPath(b, p);

            // 月牙
            RectangleF mr = new RectangleF(r.X + Dpi.F(8.5f), r.Y + Dpi.F(8f), Dpi.F(15.5f), Dpi.F(15.5f));
            using (GraphicsPath mp = Theme.MoonPath(mr, 0.58f, -0.34f, 0.92f))
            using (SolidBrush mb = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
                g.FillPath(mb, mp);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
                g.FillEllipse(b, r.X + Dpi.F(22f), r.Y + Dpi.F(9f), Dpi.F(2.6f), Dpi.F(2.6f));

            Theme.Text(g, "静屏", Theme.fTitle, Theme.Ink, rTitle, StringAlignment.Near, StringAlignment.Center);

            // 英文标记：紧跟标题右侧、与标题基线对齐（原来是单独一行，会挤乱头部节奏）
            SizeF tw = g.MeasureString("静屏", Theme.fTitle, 2000, StringFormat.GenericTypographic);
            float sx = rTitle.X + tw.Width + Dpi.F(11f);
            float sy = rTitle.Y + Dpi.F(16.6f);
            float tr = 1.15f * Dpi.S;
            Theme.TextTrackedAt(g, "QUIET", Theme.fSub, Theme.Ink3, sx, sy, tr);
            float wq = Theme.TrackWidth(g, "QUIET", Theme.fSub, tr);
            Theme.TextTrackedAt(g, "SCREEN", Theme.fSub, Theme.Ink3, sx + wq + Dpi.F(5f) + tr, sy, tr);
        }

        void DrawWindowButtons(Graphics g)
        {
            Color c1 = Theme.Mix(Theme.Ink3, Theme.Ink, hoverClose);
            Color c2 = Theme.Mix(Theme.Ink3, Theme.Ink, hoverMin);

            if (hoverClose > 0.02f)
                using (SolidBrush b = new SolidBrush(Theme.Overlay((int)(18 * hoverClose))))
                    g.FillEllipse(b, rClose);

            float pad = Dpi.F(6.5f);
            using (Pen p = new Pen(c1, Dpi.F(1.5f)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawLine(p, rClose.X + pad, rClose.Y + pad, rClose.Right - pad, rClose.Bottom - pad);
                g.DrawLine(p, rClose.Right - pad, rClose.Y + pad, rClose.X + pad, rClose.Bottom - pad);
            }

            if (hoverMin > 0.02f)
                using (SolidBrush b = new SolidBrush(Theme.Overlay((int)(18 * hoverMin))))
                    g.FillEllipse(b, rMin);

            using (Pen p = new Pen(c2, Dpi.F(1.5f)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawLine(p, rMin.X + pad, rMin.Y + rMin.Height / 2f, rMin.Right - pad, rMin.Y + rMin.Height / 2f);
            }

            DrawThemeButton(g);
        }

        /// <summary>日间显示月亮（点了进深夜），深夜显示太阳（点了回日间）。</summary>
        void DrawThemeButton(Graphics g)
        {
            Color c = Theme.Mix(Theme.Ink3, Theme.Ink, hoverTheme);

            if (hoverTheme > 0.02f)
                using (SolidBrush b = new SolidBrush(Theme.Overlay((int)(18 * hoverTheme))))
                    g.FillEllipse(b, rTheme);

            // 点下去时图标轻轻放大再回位，替代"整屏变灰"的过场
            GraphicsState gs = null;
            if (themePop > 0.01f)
            {
                float cx = rTheme.X + rTheme.Width / 2f, cy = rTheme.Y + rTheme.Height / 2f;
                float sc = 1f + 0.24f * themePop;
                gs = g.Save();
                g.TranslateTransform(cx, cy);
                g.ScaleTransform(sc, sc);
                g.TranslateTransform(-cx, -cy);
            }

            if (!night)
            {
                RectangleF mr = new RectangleF(rTheme.X + Dpi.F(5f), rTheme.Y + Dpi.F(4.6f), Dpi.F(12.4f), Dpi.F(12.4f));
                using (GraphicsPath p = Theme.MoonPath(mr, 0.52f, -0.34f, 0.9f))
                using (SolidBrush b = new SolidBrush(c))
                    g.FillPath(b, p);
            }
            else
            {
                float cx = rTheme.X + rTheme.Width / 2f;
                float cy = rTheme.Y + rTheme.Height / 2f;
                float rr = Dpi.F(3.4f);
                using (SolidBrush b = new SolidBrush(c))
                    g.FillEllipse(b, cx - rr, cy - rr, rr * 2, rr * 2);
                using (Pen p = new Pen(c, Dpi.F(1.35f)))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        g.DrawLine(p,
                            cx + (float)Math.Cos(a) * Dpi.F(5.9f), cy + (float)Math.Sin(a) * Dpi.F(5.9f),
                            cx + (float)Math.Cos(a) * Dpi.F(8.1f), cy + (float)Math.Sin(a) * Dpi.F(8.1f));
                    }
                }
            }

            if (gs != null) g.Restore(gs);
        }

        void DrawSegTrack(Graphics g)
        {
            RectangleF tr = rSeg;
            Theme.Fill(g, tr, tr.Height / 2f, Theme.Track);
        }

        void DrawSegThumb(Graphics g)
        {
            RectangleF tr = rSeg;
            float pad = Dpi.F(4);
            float w = (tr.Width - pad * 2) / 2f;
            float tx = tr.X + pad + modeT * w;
            RectangleF thumb = new RectangleF(tx, tr.Y + pad, w, tr.Height - pad * 2);

            Theme.Shadow(g, thumb, thumb.Height / 2f, 26, Dpi.F(1.5f));
            Theme.Fill(g, thumb, thumb.Height / 2f, Theme.Thumb);
            if (nightT > 0.02f)
                Theme.Stroke(g, thumb, thumb.Height / 2f, Color.FromArgb((int)(16 * nightT), 255, 255, 255), Dpi.F(1));

            string[] labels = new string[] { "黑屏", "关机" };
            for (int i = 0; i < 2; i++)
            {
                float cx = tr.X + pad + w * i + w / 2f;
                float sel = 1f - Math.Min(1f, Math.Abs(tx + w / 2f - cx) / w);
                Color col = Theme.Mix(Theme.Ink2, Theme.Ink, sel);
                RectangleF rr = new RectangleF(cx - w / 2f, tr.Y, w, tr.Height);
                Theme.TextC(g, labels[i], Theme.fSegOn, col, rr);
            }
        }

        void DrawCard(Graphics g)
        {
            RectangleF c = new RectangleF(rCard.X + shakeOff, rCard.Y, rCard.Width, rCard.Height);
            Theme.Shadow(g, c, Dpi.F(26), 30, Dpi.F(6));
            Theme.Fill(g, c, Dpi.F(26), Theme.Card);
            if (nightT > 0.02f)
                Theme.Stroke(g, c, Dpi.F(26), Color.FromArgb((int)(20 * nightT), 255, 255, 255), Dpi.F(1));
        }

        void DrawHint(Graphics g)
        {
            string s;
            Color c;
            if (hintError != null && hintErrT > 0.05f)
            {
                s = hintError;
                c = Theme.Alpha(Theme.Red, (int)(235 * hintErrT));
            }
            else
            {
                s = "双击数字可直接键盘输入 · 拖动或滚轮调节";
                c = Theme.Ink3;
            }
            Theme.TextC(g, s, Theme.fHint, c, rHint);
        }

        void DrawLockRow(Graphics g, Color ac1, Color ac2)
        {
            // 两套文案 + 两个图标同一时刻只画一套：先淡出，再淡入，各带 4px 位移。
            bool second; int a; float dy;
            Crossfade(modeT, out second, out a, out dy);
            if (a <= 3) return;

            if (!second)
            {
                Color ink = Theme.Alpha(Theme.Ink, a);
                Color ink2 = Theme.Alpha(Theme.Ink2, a);

                // 锁屏 → 防窥 的图标换位同样走先出后进
                bool eye; int ia; float idy;
                Crossfade(afterT, out eye, out ia, out idy);
                if (ia > 3)
                {
                    if (!eye) DrawLockGlyph(g, Theme.Alpha(Theme.Ink2, ia), dy + idy);
                    else DrawEyeGlyph(g, Theme.Alpha(Theme.Ink2, ia), dy + idy);
                }

                Theme.Text(g, "到点后", Theme.fToggle, ink,
                    new RectangleF(rLockText.X + Dpi.F(21), rLockText.Y + dy, Dpi.F(76), rLockText.Height),
                    StringAlignment.Near, StringAlignment.Center);

                DrawAfterPicker(g, a, dy);
            }
            else
            {
                Color ink2 = Theme.Alpha(Theme.Ink2, a);
                DrawPowerGlyph(g, ink2, dy);
                Theme.Text(g, "到点后立即关机，请先保存工作", Theme.fToggle, ink2,
                    new RectangleF(rLockText.X + Dpi.F(21), rLockText.Y + dy, rLockText.Width, rLockText.Height),
                    StringAlignment.Near, StringAlignment.Center);
            }
        }

        void DrawLockGlyph(Graphics g, Color c, float oy)
        {
            RectangleF lr = new RectangleF(rLockText.X, rLockText.Y + Dpi.F(4.5f) + oy, Dpi.F(13), Dpi.F(15));
            using (Pen p = new Pen(c, Dpi.F(1.4f)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, lr.X + Dpi.F(1.6f), lr.Y, lr.Width - Dpi.F(3.2f), Dpi.F(10), 180f, 180f);
            }
            using (SolidBrush b = new SolidBrush(c))
            using (GraphicsPath p = Theme.Round(new RectangleF(lr.X, lr.Y + Dpi.F(6.5f), lr.Width, Dpi.F(8.5f)), Dpi.F(2.6f)))
                g.FillPath(b, p);
        }

        void DrawEyeGlyph(Graphics g, Color c, float oy)
        {
            float cx = rLockText.X + Dpi.F(6.5f), cy = rLockText.Y + Dpi.F(13f) + oy;
            using (Pen p = new Pen(c, Dpi.F(1.4f)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                using (GraphicsPath eye = new GraphicsPath())
                {
                    eye.AddBezier(cx - Dpi.F(6.5f), cy, cx - Dpi.F(3f), cy - Dpi.F(5f), cx + Dpi.F(3f), cy - Dpi.F(5f), cx + Dpi.F(6.5f), cy);
                    eye.AddBezier(cx + Dpi.F(6.5f), cy, cx + Dpi.F(3f), cy + Dpi.F(5f), cx - Dpi.F(3f), cy + Dpi.F(5f), cx - Dpi.F(6.5f), cy);
                    g.DrawPath(p, eye);
                }
                g.DrawLine(p, cx - Dpi.F(6f), cy + Dpi.F(6f), cx + Dpi.F(6f), cy - Dpi.F(6f));
            }
        }

        void DrawPowerGlyph(Graphics g, Color c, float oy)
        {
            RectangleF lr = new RectangleF(rLockText.X, rLockText.Y + Dpi.F(5f) + oy, Dpi.F(13), Dpi.F(13));
            using (Pen p = new Pen(c, Dpi.F(1.4f)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, lr.X + Dpi.F(1.5f), lr.Y + Dpi.F(1.5f), lr.Width - Dpi.F(3f), lr.Height - Dpi.F(3f), -50f, 280f);
                g.DrawLine(p, lr.X + lr.Width / 2f, lr.Y - Dpi.F(1.5f), lr.X + lr.Width / 2f, lr.Y + Dpi.F(5.5f));
            }
        }

        /// <summary>到点后行为：锁屏 / 防窥，两段小胶囊。</summary>
        void DrawAfterPicker(Graphics g, int a, float oy)
        {
            if (a <= 3) return;
            RectangleF r = new RectangleF(rAfter.X, rAfter.Y + oy, rAfter.Width, rAfter.Height);

            Theme.Fill(g, r, r.Height / 2f, Theme.Alpha(Theme.Track, a));

            float pad = Dpi.F(3);
            float w = (r.Width - pad * 2) / 2f;
            float tx = r.X + pad + afterT * w;
            RectangleF thumb = new RectangleF(tx, r.Y + pad, w, r.Height - pad * 2);
            Theme.Shadow(g, thumb, thumb.Height / 2f, (int)(22 * a / 255f), Dpi.F(1.2f));
            Theme.Fill(g, thumb, thumb.Height / 2f, Theme.Alpha(Theme.Thumb, a));

            string[] labels = new string[] { "锁屏", "防窥" };
            for (int i = 0; i < 2; i++)
            {
                float cx = r.X + pad + w * i + w / 2f;
                float sel = 1f - Math.Min(1f, Math.Abs(tx + w / 2f - cx) / w);
                Color col = Theme.Mix(Theme.Ink2, Theme.Ink, sel);
                RectangleF rr = new RectangleF(cx - w / 2f, r.Y, w, r.Height);
                Theme.TextC(g, labels[i], Theme.fHint, Theme.Alpha(col, a), rr);
            }
        }


        void DrawButton(Graphics g, Color ac1, Color ac2)
        {
            RectangleF r = rBtn;
            float press = btnPress;
            float shrink = press * Dpi.F(2.2f);
            r = new RectangleF(r.X + shrink, r.Y + shrink * 0.6f, r.Width - shrink * 2, r.Height - shrink * 2);
            float rad = r.Height / 2f;

            if (running)
            {
                Theme.Fill(g, r, rad, Theme.Idle);
                Theme.Stroke(g, r, rad, Theme.Overlay(22), Dpi.F(1));

                string txt = "取消倒计时";
                SizeF sz = g.MeasureString(txt, Theme.fBtn, 1000, StringFormat.GenericTypographic);
                float tx = r.X + (r.Width - sz.Width) / 2f;
                float cy = r.Y + r.Height / 2f;
                float rr = Dpi.F(3.1f);
                float dx = tx - Dpi.F(14);

                using (SolidBrush b = new SolidBrush(Theme.Alpha(ac1, 55)))
                    g.FillEllipse(b, dx - rr * 2.3f, cy - rr * 2.3f, rr * 4.6f, rr * 4.6f);
                using (SolidBrush b = new SolidBrush(ac1))
                    g.FillEllipse(b, dx - rr, cy - rr, rr * 2, rr * 2);

                Theme.TextC(g, txt, Theme.fBtn, Theme.Ink,
                    new RectangleF(r.X, r.Y - Dpi.F(0.5f), r.Width, r.Height));
                return;
            }

            // 彩色投影（深夜模式下压暗，避免在暗底上糊成一团橙色雾气）
            Theme.Glow(g, new RectangleF(r.X + Dpi.F(30), r.Bottom - Dpi.F(26), r.Width - Dpi.F(60), Dpi.F(46)),
                ac1, (int)(44 - 20 * nightT));

            RectangleF adj = new RectangleF(r.X, r.Y, r.Width, r.Height);
            using (GraphicsPath pill = Theme.Round(adj, rad))
            {
                // 底色必须是 0° 水平渐变：GDI+ 的斜角渐变会平铺，接缝正好在按钮中间留下一道亮线
                using (LinearGradientBrush b = new LinearGradientBrush(adj, ac1, ac2, 0f))
                    g.FillPath(b, pill);

                // 顶部柔光：整颗胶囊内垂直衰减，62% 处归零，不产生直边
                ColorBlend cb = new ColorBlend(4);
                cb.Colors = new Color[] {
                    Color.FromArgb(78, 255, 255, 255),
                    Color.FromArgb(26, 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255) };
                cb.Positions = new float[] { 0f, 0.40f, 0.62f, 1f };
                using (LinearGradientBrush hl = new LinearGradientBrush(adj, Color.White, Color.White, 90f))
                {
                    hl.InterpolationColors = cb;
                    g.FillPath(hl, pill);
                }

                // 底部内阴影：给胶囊一点体积感
                ColorBlend cb2 = new ColorBlend(3);
                cb2.Colors = new Color[] {
                    Color.FromArgb(0, 0, 0, 0),
                    Color.FromArgb(0, 0, 0, 0),
                    Color.FromArgb(28, 0, 0, 0) };
                cb2.Positions = new float[] { 0f, 0.56f, 1f };
                using (LinearGradientBrush bs = new LinearGradientBrush(adj, Color.Black, Color.Black, 90f))
                {
                    bs.InterpolationColors = cb2;
                    g.FillPath(bs, pill);
                }
            }

            if (press > 0.02f)
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(26 * press), 0, 0, 0)))
                using (GraphicsPath p = Theme.Round(adj, rad))
                    g.FillPath(b, p);

            // 文案跟着底色一起过渡：淡出 → 换字 → 淡入，不再硬切
            bool second; int la; float ldy;
            Crossfade(modeT, out second, out la, out ldy);
            if (la > 3)
            {
                string label = second ? "开始倒计时 · 关机" : "开始倒计时 · 黑屏";
                Theme.TextC(g, label, Theme.fBtn, Color.FromArgb(la, 255, 255, 255),
                    new RectangleF(adj.X, adj.Y - Dpi.F(0.5f) + ldy, adj.Width, adj.Height));
            }
        }

        void DrawStatus(Graphics g, Color ac1)
        {
            // 模式切换时状态栏也跟着淡出/淡入；倒计时进行中或自定义提示时不干预
            if (modeAnim && !running && statusOverride.Length == 0)
            {
                bool second; int a; float dy;
                Crossfade(modeT, out second, out a, out dy);
                if (a > 3) DrawStatusLine(g, ReadyText(second ? 1 : 0), a, dy, ac1);
                return;
            }
            DrawStatusLine(g, StatusText(), 255, 0f, ac1);
        }

        void DrawStatusLine(Graphics g, string s, int alpha, float dy, Color ac1)
        {
            SizeF sz = g.MeasureString(s, Theme.fStatus, 2000, StringFormat.GenericTypographic);
            float dot = Dpi.F(6);
            float total = sz.Width + dot + Dpi.F(8);
            float x = ClientSize.Width / 2f - total / 2f;
            float cy = rStatus.Y + rStatus.Height / 2f + dy;

            Color dc = running ? ac1 : (statusOverride.Length > 0 ? Theme.Mix(Theme.Ink3, ac1, 0.5f) : Theme.Ink3);
            using (SolidBrush b = new SolidBrush(Theme.Alpha(dc, 70 * alpha / 255)))
                g.FillEllipse(b, x - dot * 0.6f, cy - dot * 0.8f, dot * 2.2f, dot * 2.2f);
            using (SolidBrush b = new SolidBrush(Theme.Alpha(dc, alpha)))
                g.FillEllipse(b, x, cy - dot / 2f, dot, dot);

            Theme.Text(g, s, Theme.fStatus, Theme.Alpha(Theme.Ink2, alpha),
                new RectangleF(x + dot + Dpi.F(8), rStatus.Y + dy, sz.Width + 4, rStatus.Height),
                StringAlignment.Near, StringAlignment.Center);
        }

        // ================= 输入 =================

        bool OverAt(RectangleF r, int segIndex, Point p)
        {
            if (!r.Contains(p)) return false;
            if (segIndex < 0) return true;
            float pad = Dpi.F(4);
            float w = (r.Width - pad * 2) / 2f;
            float x0 = r.X + pad + w * segIndex;
            return p.X >= x0 && p.X <= x0 + w;
        }

        bool Over(RectangleF r, int segIndex) { return OverAt(r, segIndex, PointToClient(Cursor.Position)); }
        bool OverSmall(RectangleF r) { return r.Contains(PointToClient(Cursor.Position)); }
        bool OverSwitch() { return mode == 0 && OverSmall(rAfter); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragCol >= 0) { DragWheel(e); return; }

            bool hand = Over(rBtn, -1) || Over(rSeg, 0) || Over(rSeg, 1) || OverSwitch()
                     || OverSmall(rClose) || OverSmall(rMin) || OverSmall(rTheme) || rPicker.Contains(e.Location);
            Cursor = hand ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            // 点击别处即结束键盘输入
            if (editCol >= 0 && WheelColumnAt(e.Location) != editCol) CommitEdit();

            if (rClose.Contains(e.Location)) { closingForReal = false; Close(); return; }
            if (rMin.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
            if (rTheme.Contains(e.Location))
            {
                night = !night;
                nightT = night ? 1f : 0f;
                Theme.Night = nightT;
                themePop = 1f;
                AppSettings.Save(this);
                Invalidate();
                return;
            }

            if (OverAt(rBtn, -1, e.Location))
            {
                btnPress = 1f;
                btnArmed = true;
                Invalidate();
                return;
            }
            if (OverAt(rSeg, 0, e.Location)) { SetMode(0); return; }
            if (OverAt(rSeg, 1, e.Location)) { SetMode(1); return; }
            if (mode == 0 && rAfter.Contains(e.Location))
            {
                float half = rAfter.X + rAfter.Width / 2f;
                int want = e.Location.X >= half ? 1 : 0;
                if (want != afterMode)
                {
                    afterMode = want;
                    BeginAfterAnim();
                    AppSettings.Save(this);
                    Invalidate();
                }
                return;
            }

            if (rPicker.Contains(e.Location) && (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle))
            {
                if (e.Button == MouseButtons.Left)
                {
                    // 手动双击判定（避免与拖动冲突）
                    int c = WheelColumnAt(e.Location);
                    if (c >= 0 && c == lastClickCol && (DateTime.Now - lastClickTime).TotalMilliseconds < 380
                        && Math.Abs(e.X - lastClickPt.X) < Dpi.F(8) && Math.Abs(e.Y - lastClickPt.Y) < Dpi.F(8))
                    {
                        lastClickCol = -1;
                        BeginEdit(c);
                        return;
                    }
                    lastClickCol = c;
                    lastClickTime = DateTime.Now;
                    lastClickPt = e.Location;
                }
                BeginDrag(e);
                return;
            }

            // 拖动窗口
            if (e.Y < Dpi.F(76) && e.Button == MouseButtons.Left)
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragCol >= 0) EndDrag();

            bool hit = btnArmed && OverAt(rBtn, -1, e.Location);
            btnArmed = false;
            if (hit)
            {
                if (running) CancelCountdown(true);
                else StartCountdown();
            }
            btnPress = 0f;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!rCard.Contains(e.Location)) return;
            int c = WheelColumnAt(e.Location);
            if (c < 0) return;
            wheelAccum += e.Delta;
            int steps = wheelAccum / 120;
            if (steps == 0) return;
            wheelAccum -= steps * 120;
            NudgeWheel(c, steps);
            if (hintError != null) hintError = null;
        }

        internal void SetMode(int m)
        {
            if (mode == m) return;
            mode = m;
            statusOverride = "";     // 别让上一轮的「已恢复 · 黑屏结束」留在新的关机模式里
            BeginModeAnim();
            AppSettings.Save(this);
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData) { return true; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (editCol >= 0)
            {
                if (e.KeyCode == Keys.Escape) { editCol = -1; Invalidate(); e.Handled = true; return; }
                if (e.KeyCode == Keys.Enter) { CommitEdit(); e.Handled = true; return; }
                if (e.KeyCode == Keys.Back)
                {
                    if (editBuf.Length > 0) editBuf = editBuf.Substring(0, editBuf.Length - 1);
                    Invalidate(); e.Handled = true; return;
                }
                if (e.KeyCode == Keys.Up) { StepEdit(1); e.Handled = true; return; }
                if (e.KeyCode == Keys.Down) { StepEdit(-1); e.Handled = true; return; }
                if (e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9) { TypeDigit((char)('0' + (e.KeyCode - Keys.D0))); e.Handled = true; return; }
                if (e.KeyCode >= Keys.NumPad0 && e.KeyCode <= Keys.NumPad9) { TypeDigit((char)('0' + (e.KeyCode - Keys.NumPad0))); e.Handled = true; return; }
                return;
            }
            if (e.KeyCode == Keys.Escape && running) { CancelCountdown(true); return; }
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                if (running) CancelCountdown(true); else StartCountdown();
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (editCol >= 0)
            {
                if (e.KeyChar >= '0' && e.KeyChar <= '9') { TypeDigit(e.KeyChar); e.KeyChar = (char)0; }
                return;
            }
        }
    }
}



