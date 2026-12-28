using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>定时页：黑屏 / 关机 + 时/分/秒 滚轮 + 到点后 + 开始按钮。</summary>
    sealed class TimerPage : Page
    {
        public override string Title { get { return "定时"; } }

        // 滚轮状态
        readonly double[] pos = new double[3];
        readonly double[] vel = new double[3];
        readonly double[] target = new double[3];
        readonly bool[] targetOn = new bool[3];
        int dragCol = -1;
        PointF dragOrigin;
        double dragPos0;
        int editCol = -1;
        string editBuf = "";
        bool caretOn;
        DateTime caretStamp = DateTime.MinValue;
        DateTime lastClickStamp = DateTime.MinValue;
        int lastClickCol = -1;

        // 运行状态：息屏 / 关机 各一条倒计时，互不排斥——关机在倒计时时照样能再约一条息屏
        readonly bool[] run = new bool[2];
        readonly DateTime[] deadline = new DateTime[2];
        readonly int[] lastSec = new int[] { -1, -1 };
        readonly bool[] segDots = new bool[2];
        int shownMode = -1;       // 悬浮窗眼下显示的是哪一条
        string error;
        DateTime errorStamp = DateTime.MinValue;
        float shakeOff;

        // 布局
        RectangleF rSeg, rCard, rHint, rAfter, rAfterSeg, rCta, rStatus;
        float rowH;

        float hoverSeg0, hoverSeg1, hoverCta, hoverAfter;
        float pressCta;
        CountdownWindow cd;

        public TimerPage()
        {
            LoadWheel();
        }

        /// <summary>当前选中的模式是否在倒计时（按钮、滚轮、提示都只看这一条）。</summary>
        public bool Running { get { return run[AppState.Mode]; } }

        /// <summary>任意一条倒计时在跑（切去别的页也要继续走）。</summary>
        public bool AnyRunning { get { return run[0] || run[1]; } }

        public override void Layout()
        {
            RectangleF v = Host.View;
            float w = v.Width;
            float cx = v.X + w / 2f;

            float segW = Math.Min(Dpi.F(240), w);
            rSeg = new RectangleF(cx - segW / 2f, v.Y + Dpi.F(6), segW, Dpi.F(34));

            float et = Host.ExpandT;
            rCard = new RectangleF(v.X, rSeg.Bottom + Dpi.F(14), w, Dpi.F(246f + 16f * et));
            rowH = Dpi.F(46f + 4f * et);

            rHint = new RectangleF(v.X, rCard.Bottom + Dpi.F(8), w, Dpi.F(16));

            float afterW = Math.Min(Dpi.F(120), w * 0.4f);
            rAfter = new RectangleF(v.X + Dpi.F(4), rHint.Bottom + Dpi.F(16), w - Dpi.F(8), Dpi.F(30));
            rAfterSeg = new RectangleF(rAfter.Right - afterW, rAfter.Y + Dpi.F(1), afterW, Dpi.F(28));

            float ctaW = Math.Min(Dpi.F(520), w);
            float ctaH = Dpi.F(50f + 6f * et);
            rCta = new RectangleF(cx - ctaW / 2f, v.Bottom - ctaH - Dpi.F(26), ctaW, ctaH);
            rStatus = new RectangleF(v.X, rCta.Bottom + Dpi.F(9), w, Dpi.F(18));
        }

        public override void OnShow()
        {
            Layout();
        }

        public override void Draw(Graphics g, RectangleF view)
        {
            DrawSeg(g);
            DrawWheel(g);
            DrawHint(g);
            DrawAfter(g);
            DrawCta(g);
            DrawStatus(g);
        }

        // ---------------- 分段 ----------------
        void DrawSeg(Graphics g)
        {
            segDots[0] = run[0];
            segDots[1] = run[1];
            Skin.Seg(g, rSeg, new string[] { "息屏", "关机" }, AppState.Mode, AppState.Mode == 1, segDots);
        }

        // ---------------- 滚轮 ----------------
        void DrawWheel(Graphics g)
        {
            RectangleF card = rCard;
            card.X += shakeOff;

            Skin.CardBox(g, card, Dpi.F(16));

            float cy = card.Y + card.Height / 2f;
            float colW = card.Width / 3f;

            GraphicsState st = g.Save();
            using (GraphicsPath clip = Theme.Round(card, Dpi.F(16)))
                g.SetClip(clip);

            // 中央高亮
            RectangleF pill = new RectangleF(card.X + Dpi.F(12), cy - rowH / 2f + Dpi.F(2),
                                             card.Width - Dpi.F(24), rowH - Dpi.F(4));
            Theme.Fill(g, pill, Dpi.F(14), Skin.AccSel);

            for (int c = 0; c < 3; c++)
            {
                // 倒计时期间表盘直接显示「剩余」，跟按钮、悬浮窗是同一个数；
                // 否则表盘停在设定值、按钮在走，看起来就像对不上。
                double p;
                if (run[AppState.Mode])
                {
                    int rem = Remaining(AppState.Mode);
                    p = c == 0 ? rem / 3600 : (c == 1 ? (rem % 3600) / 60 : rem % 60);
                }
                else p = pos[c];
                int center = (int)Math.Floor(p + 0.5);
                double frac = p - center;
                float ccx = card.X + colW * (c + 0.5f) + shakeOff;

                for (int k = -3; k <= 3; k++)
                {
                    double t = k - frac;
                    double ad = Math.Abs(t);
                    if (ad > 2.8) continue;

                    int val = Mod(center + k, c == 0 ? 24 : 60);
                    float y = cy + (float)t * rowH;
                    int alpha = (int)(255.0 * Math.Max(0.0, 1.0 - ad / 2.35));
                    if (alpha < 4) continue;
                    float scale = (float)(1.0 - 0.27 * Math.Min(ad, 1.0)
                                        - 0.16 * Math.Max(0.0, Math.Min(ad - 1.0, 1.0)));

                    GraphicsState gs = g.Save();
                    g.TranslateTransform(ccx, y);
                    g.ScaleTransform(scale, scale);

                    bool editing = (editCol == c) && ad < 0.5;
                    if (editing)
                    {
                        string shown = editBuf.Length > 0 ? editBuf : val.ToString("00");
                        Font fe = Skin.NumB(Dpi.F(34));
                        SizeF sz = g.MeasureString(shown, fe, 400, StringFormat.GenericTypographic);
                        Skin.TextC(g, shown, fe, Skin.Ink,
                            new RectangleF(-Dpi.F(90), -rowH / 2f, Dpi.F(180), rowH));
                        if (caretOn)
                        {
                            using (SolidBrush b = new SolidBrush(Skin.Acc1))
                                g.FillRectangle(b, sz.Width / 2f + Dpi.F(2), -Dpi.F(11), Dpi.F(1.8f), Dpi.F(22));
                        }
                    }
                    else
                    {
                        string s = val.ToString("00");
                        Font fn = Skin.NumB(Dpi.F((float)Math.Round(36 + 6 * Host.ExpandT)));   // 取整成 7 档，不然每帧一个新字号、字体缓存全崩、MeasureString 每帧重算
                        Skin.TextC(g, s, fn, Color.FromArgb(alpha, Skin.Ink),
                            new RectangleF(-Dpi.F(90), -rowH / 2f - Dpi.F(1f), Dpi.F(180), rowH));

                        if (ad < 0.55)
                        {
                            float hw = g.MeasureString(s, fn, 400, StringFormat.GenericTypographic).Width / 2f;
                            int ua = (int)(255 * (1 - ad / 0.55));
                            Skin.TextL(g, Units[c], Skin.F(12f), Color.FromArgb(ua, Skin.Ink3),
                                new RectangleF(hw + Dpi.F(5), -rowH / 2f, Dpi.F(40), rowH));
                        }
                    }
                    g.Restore(gs);
                }
            }

            // 上下渐隐
            float fadeH = Dpi.F(38);
            Color c0 = Color.FromArgb(0, Skin.Card.R, Skin.Card.G, Skin.Card.B);
            RectangleF ftop = new RectangleF(card.X, card.Y, card.Width, fadeH);
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(ftop.X, ftop.Y, ftop.Width, Math.Max(ftop.Height, 2)), Skin.Card, c0, 90f))
                g.FillRectangle(b, ftop);
            RectangleF fbot = new RectangleF(card.X, card.Bottom - fadeH, card.Width, fadeH);
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(fbot.X, fbot.Y, fbot.Width, Math.Max(fbot.Height, 2)), c0, Skin.Card, 90f))
                g.FillRectangle(b, fbot);

            g.Restore(st);
        }

        static readonly string[] Units = new string[] { "时", "分", "秒" };

        static int Mod(int a, int n)
        {
            int r = a % n;
            return r < 0 ? r + n : r;
        }

        void DrawHint(Graphics g)
        {
            if (error != null)
            {
                Skin.TextC(g, error, Skin.F(12f), Skin.Red, rHint);
                return;
            }
            if (Running)
            {
                Skin.TextC(g, "倒计时进行中 · 点下方按钮可取消", Skin.F(11.5f), Skin.Ink3, rHint);
                return;
            }
            if (run[1 - AppState.Mode])
            {
                Skin.TextC(g, (AppState.Mode == 0 ? "关机" : "息屏") + "倒计时进行中 · 这里也可以再约一条",
                    Skin.F(11.5f), Skin.Ink3, rHint);
                return;
            }
            Skin.TextC(g, "双击数字可直接键入 · 拖动或滚动调节 · 滚动首尾相连",
                Skin.F(11.5f), Skin.Ink3, rHint);
        }

        void DrawAfter(Graphics g)
        {
            bool dim = AppState.Mode == 1;
            int a = dim ? 120 : 255;

            Color ic = Color.FromArgb(a, Skin.Ink2);
            Ico.Draw(g, "screen", new RectangleF(rAfter.X + Dpi.F(2), rAfter.Y + Dpi.F(7), Dpi.F(16), Dpi.F(16)), ic, Dpi.F(1.6f));
            Skin.TextL(g, "到点后", Skin.F(13f), Color.FromArgb(a, Skin.Ink),
                new RectangleF(rAfter.X + Dpi.F(26), rAfter.Y, Dpi.F(120), rAfter.Height));

            if (dim)
            {
                Skin.TextL(g, "关机模式无需设置", Skin.F(11.5f), Color.FromArgb(150, Skin.Ink3),
                    new RectangleF(rAfter.X + Dpi.F(90), rAfter.Y, Dpi.F(160), rAfter.Height));
                return;
            }
            Skin.TextR(g, AfterLine(), Skin.F(12f), Color.FromArgb(170, Skin.Ink3), rAfterSeg);
        }

        void DrawCta(Graphics g)
        {
            RectangleF r = rCta;
            float push = pressCta * Dpi.F(1.5f);
            r.Y += push;

            Color c1 = Skin.Acc1, c2 = Skin.Acc2;
            if (hoverCta > 0.01f)
            {
                c1 = Theme.Mix(c1, Color.White, 0.12f * hoverCta);
                c2 = Theme.Mix(c2, Color.White, 0.12f * hoverCta);
            }

            Theme.Shadow(g, r, Dpi.F(16), Skin.Night > .5f ? 90 : 60, Dpi.F(4));
            using (GraphicsPath p = Theme.Round(r, Dpi.F(16)))
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(r.X, r.Y, Math.Max(r.Width, 2), Math.Max(r.Height, 2)), c1, c2, 25f))
                g.FillPath(b, p);

            string label;
            if (run[AppState.Mode])
            {
                int rem = Remaining(AppState.Mode);
                label = "取消倒计时 · " + Clock(rem);
            }
            else label = AppState.Mode == 1 ? "开始倒计时 · 关机" : "开始倒计时 · " + AfterShort();

            Skin.TextC(g, label, Skin.FB(15.5f), Color.White, r);
        }

        static string AfterShort()
        {
            switch (AppState.After)
            {
                case 1: return "黑屏";
                case 2: return "图屏";
                default: return "熄屏";
            }
        }

        /// <summary>「到点后」那一行右侧的说明。</summary>
        static string AfterLine()
        {
            switch (AppState.After)
            {
                case 1: return "全屏黑 · 远程照常操作";
                case 2: return "铺遮挡图 · 远程照常操作";
                default: return "关闭显示器 · 双击亮屏";
            }
        }

        static string AfterLabel(bool running)
        {
            switch (AppState.After)
            {
                case 1: return running ? "到点全屏黑" : "全屏黑 · 远程照常操作";
                case 2: return running ? "到点铺图" : "铺遮挡图 · 远程照常操作";
                default: return running ? "到点关闭显示器" : "关闭显示器 · 双击亮屏";
            }
        }

        /// <summary>秒数 → mm:ss（超过一小时按总分钟数显示，和原来的按钮一致）。</summary>
        static string Clock(int sec)
        {
            if (sec < 0) sec = 0;
            return (sec / 60).ToString("00") + ":" + (sec % 60).ToString("00");
        }

        void DrawStatus(Graphics g)
        {
            float cx = rStatus.X + rStatus.Width / 2f;
            string s;
            Color dot;
            if (run[0] && run[1])
            {
                s = "倒计时中 · 息屏 " + Clock(Remaining(0)) + " · 关机 " + Clock(Remaining(1));
                dot = Skin.Acc1;
            }
            else if (run[0])
            {
                s = "倒计时中 · " + AfterLabel(true);
                dot = Skin.Acc1;
            }
            else if (run[1])
            {
                s = "倒计时中 · 到点关机";
                dot = Skin.Acc1;
            }
            else if (Blanker.Active)
            {
                s = "息屏中 · 按 " + (Blanker.ExitLabel.Length > 0 ? Blanker.ExitLabel : "Ctrl+Alt+B") + " 恢复";
                dot = Skin.Acc1;
            }
            else
            {
                s = AppState.Mode == 1 ? "就绪 · 关机模式" : ("就绪 · " + AfterLabel(false));
                dot = Skin.Ink3;
            }

            Font f = Skin.F(11.5f);
            SizeF sz = g.MeasureString(s, f, 2000, StringFormat.GenericTypographic);
            float x = cx - (sz.Width + Dpi.F(14)) / 2f;
            using (SolidBrush b = new SolidBrush(dot))
                g.FillEllipse(b, x, rStatus.Y + rStatus.Height / 2f - Dpi.F(2.5f), Dpi.F(5), Dpi.F(5));
            Skin.TextL(g, s, f, Skin.Ink3,
                new RectangleF(x + Dpi.F(12), rStatus.Y, sz.Width + Dpi.F(4), rStatus.Height));
        }

        // ---------------- 交互 ----------------
        public override void OnDown(PointF p)
        {
            if (rSeg.Contains(p))
            {
                SetMode(p.X < rSeg.X + rSeg.Width / 2f ? 0 : 1);
                return;
            }

            if (rCta.Contains(p))
            {
                pressCta = 1f;
                ToggleRun();
                return;
            }

            if (!Running && AppState.Mode == 0 && rAfterSeg.Contains(p))
            {
                return;   // 「到点后」只是一行说明，不再提供选项
            }

            if (!Running && rCard.Contains(p))
            {
                int col = WheelColumn(p);
                if (col < 0) return;
                DateTime now = DateTime.Now;
                if (editCol >= 0 && editCol != col) CommitEdit();
                if (lastClickCol == col && (now - lastClickStamp).TotalMilliseconds < 420 && editCol < 0)
                {
                    BeginEdit(col);
                    return;
                }
                lastClickCol = col;
                lastClickStamp = now;

                dragCol = col;
                dragOrigin = p;
                dragPos0 = pos[col];
                vel[col] = 0;
                targetOn[col] = false;
                Host.Capture = true;
            }
        }

        public override void OnMove(PointF p)
        {
            if (dragCol >= 0)
            {
                double np = dragPos0 - (p.Y - dragOrigin.Y) / rowH;
                double d = np - pos[dragCol];
                vel[dragCol] = d * 0.5;
                pos[dragCol] = np;
                if (error != null) error = null;
            }
        }

        public override void OnUp(PointF p)
        {
            if (dragCol >= 0)
            {
                if (Math.Abs(vel[dragCol]) < 0.02) vel[dragCol] = 0;
                dragCol = -1;
                Host.Capture = false;
            }
            pressCta = 0f;
        }

        public override void OnWheel(int delta, PointF p)
        {
            if (Running) return;
            if (!rCard.Contains(p)) return;
            int col = WheelColumn(p);
            if (col < 0) return;
            if (editCol >= 0) CommitEdit();
            // 连续滚时以「正在前往的目标」为基准，不能用 pos 取整，
            // 否则上一格的缓动还没走完就又取整，越滚跳得越多
            double from = targetOn[col] ? Math.Round(target[col]) : Math.Round(pos[col]);
            target[col] = from + (delta > 0 ? 1 : -1);
            targetOn[col] = true;
            vel[col] = 0;
            if (error != null) error = null;
        }

        public override void OnKeyDown(KeyEventArgs e)
        {
            if (editCol < 0) return;
            if (e.KeyCode == Keys.Enter) { CommitEdit(); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape) { editCol = -1; editBuf = ""; e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { StepEdit(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { StepEdit(-1); e.Handled = true; }
            else if (e.KeyCode == Keys.Back && editBuf.Length > 0)
            {
                editBuf = editBuf.Substring(0, editBuf.Length - 1);
                e.Handled = true;
            }
        }

        public override void OnChar(char c)
        {
            if (editCol < 0) return;
            if (c >= '0' && c <= '9')
            {
                if (editBuf.Length >= 2) editBuf = "";
                editBuf += c;
                caretOn = true;
                caretStamp = DateTime.Now;
            }
        }

        public override void OnTick()
        {
            // 滚轮物理
            for (int c = 0; c < 3; c++)
            {
                if (dragCol == c) continue;
                if (targetOn[c])
                {
                    double d = target[c] - pos[c];
                    if (Math.Abs(d) < 0.004) { pos[c] = target[c]; targetOn[c] = false; }
                    else pos[c] += d * (Math.Abs(d) > 1.2 ? 0.34 : 0.26);
                    continue;
                }
                if (Math.Abs(vel[c]) > 0.012) { pos[c] += vel[c]; vel[c] *= 0.88; continue; }
                vel[c] = 0;
                double r = Math.Round(pos[c]);
                double diff = r - pos[c];
                if (Math.Abs(diff) > 0.0015) pos[c] += diff * 0.32;
                else pos[c] = r;
            }

            // 编辑光标
            if (editCol >= 0 && (DateTime.Now - caretStamp).TotalMilliseconds > 520)
            {
                caretOn = !caretOn;
                caretStamp = DateTime.Now;
            }

            // 报错抖动
            if (error != null && (DateTime.Now - errorStamp).TotalMilliseconds > 1400)
            {
                error = null;
            }
            if ((DateTime.Now - errorStamp).TotalMilliseconds < 320 && error != null)
            {
                double t = (DateTime.Now - errorStamp).TotalMilliseconds / 320.0;
                shakeOff = (float)(Math.Sin(t * Math.PI * 6) * Dpi.F(5) * (1 - t));
            }
            else shakeOff = 0;

            // 倒计时：两条各走各的
            for (int m = 0; m < 2; m++)
            {
                if (!run[m]) continue;
                int rem = Remaining(m);
                if (rem != lastSec[m])
                {
                    lastSec[m] = rem;
                    SyncFloating(false);
                    // 表盘在走秒，这里主动要一帧（Busy 为 false，不然画面会停在开始那一刻）
                    Host.Redraw();
                }
                if (rem <= 0) FinishCountdown(m);
            }

            // 息屏接管屏幕时悬浮窗让位；醒来后还有倒计时在跑就接着显示
            bool wantCd = AnyRunning && !Blanker.Active;
            if (cd == null ? wantCd : cd.Visible != wantCd) SyncFloating(wantCd);
        }

        int Remaining(int m)
        {
            double s = (deadline[m] - DateTime.Now).TotalSeconds;
            if (s < 0) return 0;
            return (int)Math.Ceiling(s);
        }

        /// <summary>两条都在跑时，悬浮窗显示最早到点的那条。</summary>
        int PrimaryMode()
        {
            int pm = -1;
            for (int m = 0; m < 2; m++)
                if (run[m] && (pm < 0 || deadline[m] < deadline[pm])) pm = m;
            return pm;
        }

        int WheelColumn(PointF p)
        {
            if (!rCard.Contains(p)) return -1;
            float colW = rCard.Width / 3f;
            int c = (int)((p.X - rCard.X) / colW);
            if (c < 0) c = 0;
            if (c > 2) c = 2;
            return c;
        }

        void BeginEdit(int c)
        {
            editCol = c;
            editBuf = "";
            caretOn = true;
            caretStamp = DateTime.Now;
            vel[c] = 0;
            targetOn[c] = false;
            dragCol = -1;
        }

        void CommitEdit()
        {
            if (editCol < 0) return;
            int c = editCol;
            if (editBuf.Length > 0)
            {
                int v;
                if (!int.TryParse(editBuf, out v)) v = 0;
                int max = c == 0 ? 23 : 59;
                if (v > max) v = max;
                target[c] = v + Math.Round((pos[c] - v) / (double)(max + 1)) * (max + 1);
                targetOn[c] = true;
                pos[c] = Math.Round(pos[c]);
            }
            editCol = -1;
            editBuf = "";
        }

        void StepEdit(int dir)
        {
            if (editCol < 0) return;
            int max = editCol == 0 ? 23 : 59;
            int v = editBuf.Length > 0 ? int.Parse(editBuf) : (int)Math.Round(pos[editCol]);
            v += dir;
            if (v < 0) v = max;
            if (v > max) v = 0;
            editBuf = v.ToString("00");
        }

        int Val(int c)
        {
            // 滚轮是首尾相连的，pos 可能是 70 这种越界值（显示 10），所以必须取模而不是夹紧，
            // 否则「表盘 00:01:10」会被读成 00:01:59，倒计时就跟显示的秒数差了将近一分钟。
            int max = c == 0 ? 23 : 59;
            return Mod((int)Math.Round(pos[c]), max + 1);
        }

        // ---------------- 运行控制 ----------------
        /// <summary>定时页自身没有常驻动画，只有这些状态才需要逐帧重画。</summary>
        public override bool Busy
        {
            get
            {
                if (dragCol >= 0) return true;
                if (editCol >= 0) return true;
                if (pressCta > 0.01f) return true;
                if (error != null) return true;
                if (shakeOff != 0f) return true;
                for (int c = 0; c < 3; c++)
                {
                    if (targetOn[c]) return true;
                    if (Math.Abs(vel[c]) > 0.012) return true;
                    if (Math.Abs(pos[c] - Math.Round(pos[c])) > 0.0015) return true;
                }
                return false;
            }
        }

        public void ToggleRun()
        {
            if (run[AppState.Mode]) { CancelOne(AppState.Mode, true); return; }
            StartCountdown();
        }

        /// <summary>自检用：按秒数设定并立刻开始（当前选中的模式）。</summary>
        public void StartWith(int seconds)
        {
            if (seconds < 0) seconds = 0;
            pos[0] = seconds / 3600;
            pos[1] = (seconds % 3600) / 60;
            pos[2] = seconds % 60;
            StartCountdown();
        }

        /// <summary>自检用：当前模式先开一条，切到另一模式再开一条，最后切回原模式（验证两条能并存）。</summary>
        public void StartTwoForTest(int a, int b)
        {
            int orig = AppState.Mode;
            StartWith(a);
            SetMode(1 - orig);
            StartWith(b);
            SetMode(orig);
        }

        /// <summary>切换息屏 / 关机。倒计时进行中照样能切——切过去就能给另一个模式再约一条。</summary>
        public void SetMode(int m)
        {
            m = m == 1 ? 1 : 0;
            if (m == AppState.Mode) return;
            if (editCol >= 0) CommitEdit();
            StashWheel();
            AppState.Mode = m;
            LoadWheel();
            AppState.Save();
            error = null;
            Host.Redraw();
        }

        /// <summary>把滚轮当前读数记到当前模式名下（滚轮位置是共用的，两个模式各存各的时间）。</summary>
        void StashWheel()
        {
            if (AppState.Mode == 1) { AppState.H1 = Val(0); AppState.M1 = Val(1); AppState.S1 = Val(2); }
            else { AppState.H = Val(0); AppState.M = Val(1); AppState.S = Val(2); }
        }

        /// <summary>按当前模式把设定时间装回滚轮。</summary>
        void LoadWheel()
        {
            if (AppState.Mode == 1) { pos[0] = AppState.H1; pos[1] = AppState.M1; pos[2] = AppState.S1; }
            else { pos[0] = AppState.H; pos[1] = AppState.M; pos[2] = AppState.S; }
            for (int c = 0; c < 3; c++)
            {
                target[c] = pos[c];
                targetOn[c] = false;
                vel[c] = 0;
            }
        }

        /// <summary>模式被外部改过（比如截图自检的 --shot-mode）后，把滚轮重新对上。</summary>
        public void SyncMode()
        {
            editCol = -1;
            editBuf = "";
            LoadWheel();
        }

        /// <summary>自检用：持续给秒列一个速度，模拟「拖数字」时的逐帧重绘。</summary>
        public void SelfTestSpin()
        {
            if (Running) return;
            targetOn[2] = false;
            vel[2] = 1.2;
            pos[2] += 1.2;
            if (pos[2] > 900) pos[2] = 0;
        }

        void StartCountdown()
        {
            int m = AppState.Mode;
            int total = Val(0) * 3600 + Val(1) * 60 + Val(2);
            if (total <= 0)
            {
                error = "请先设置一个时间";
                errorStamp = DateTime.Now;
                return;
            }
            StashWheel();
            AppState.Save();

            // 把滚轮内部位置收敛回 0..max（显示值不变），避免「转了好几圈」的残留值
            for (int c = 0; c < 3; c++)
            {
                pos[c] = Mod((int)Math.Round(pos[c]), c == 0 ? 24 : 60);
                targetOn[c] = false;
                vel[c] = 0;
            }

            deadline[m] = DateTime.Now.AddSeconds(total);
            lastSec[m] = -1;
            run[m] = true;

            SyncPower();
            SyncFloating(true);
            Host.Redraw();
        }

        /// <summary>只要还有一条在跑就别让系统睡；两条都停了才松开。</summary>
        void SyncPower()
        {
            Power.KeepAwake(AnyRunning);
        }

        /// <summary>
        /// 右下角悬浮倒计时：跟着最早到点的那条走；息屏接管屏幕期间（关屏 / 盖遮罩）让位，
        /// 醒来后如果还有并行的倒计时在跑，再接着显示。
        /// </summary>
        void SyncFloating(bool place)
        {
            if (cd == null && AnyRunning)
            {
                cd = new CountdownWindow();
                cd.CancelRequested += delegate
                {
                    int m = shownMode >= 0 ? shownMode : PrimaryMode();
                    CancelOne(m, true);
                };
            }
            bool show = AnyRunning && !Blanker.Active;
            if (!show)
            {
                if (cd != null && cd.Visible) { cd.Hide(); Log.I("floating: hide"); }
                return;
            }
            int pm = PrimaryMode();
            shownMode = pm;
            cd.SetState(Remaining(pm), pm);
            if (place || !cd.Visible)
            {
                cd.ShowNoActivate();
                // 主屏被让给全屏游戏时，悬浮窗要跟主界面去同一块屏
                Rectangle wa = ShellForm.TargetWorkArea();
                cd.Location = new Point(wa.Right - cd.Width - 24, wa.Bottom - cd.Height - 24);
                Log.I("floating: show mode=" + pm + " rem=" + Remaining(pm) + " place=" + place);
            }
        }

        /// <summary>
        /// 到点就执行。切到别的页之后本页收不到 OnTick，靠主循环调这个兜住，
        /// 否则「定时关机」只在你正好盯着定时页时才成立。
        /// </summary>
        public void CheckFinish()
        {
            if (!AnyRunning) return;
            for (int m = 0; m < 2; m++)
                if (run[m] && Remaining(m) <= 0) FinishCountdown(m);
        }

        /// <summary>把两条倒计时都停掉（关窗退出时用）。</summary>
        public void CancelCountdown(bool userAction)
        {
            bool any = AnyRunning;
            run[0] = false;
            run[1] = false;
            SyncPower();
            SyncFloating(false);
            if (userAction && any)
            {
                error = "已取消";
                errorStamp = DateTime.Now;
            }
            if (any) Host.Redraw();
        }

        /// <summary>只取消指定的那一条（息屏 / 关机 互不牵连）。</summary>
        void CancelOne(int m, bool userAction)
        {
            if (m < 0 || m > 1 || !run[m]) return;
            run[m] = false;
            shownMode = -1;
            SyncPower();
            SyncFloating(false);   // 另一条还在跑的话，悬浮窗立刻换过去
            if (userAction)
            {
                error = "已取消";
                errorStamp = DateTime.Now;
            }
            Host.Redraw();
        }

        void FinishCountdown(int m)
        {
            run[m] = false;
            shownMode = -1;
            SyncPower();

            if (Program.DryRun)
            {
                Log.I("countdown finished (dry-run, mode=" + m + ")");
                error = "演练：已到点（未执行）";
                errorStamp = DateTime.Now;
                SyncFloating(false);
                Host.Redraw();
                return;
            }

            if (m == 1)
            {
                Log.I("countdown finished: shutdown");
                SyncFloating(false);
                DoShutdown();
            }
            else
            {
                // 到点息屏：请系统关闭显示器，背光真正熄灭；鼠标碰不亮，双击或按任意键醒
                Log.I("countdown finished: blank");
                Host.Hide();
                Blanker.Start(AppState.After, AppState.BgImage);
                SyncFloating(false);   // 息屏接管屏幕，悬浮窗先让位
            }
            Host.Redraw();
        }

        void DoShutdown()
        {
            try
            {
                Process p = new Process();
                p.StartInfo.FileName = "shutdown.exe";
                p.StartInfo.Arguments = "/s /t 0";
                p.StartInfo.UseShellExecute = false;
                p.StartInfo.CreateNoWindow = true;
                p.Start();
                error = "已到点 · 正在关机";
                errorStamp = DateTime.Now;
                Log.I("shutdown now");
            }
            catch (Exception ex)
            {
                Log.I("shutdown failed: " + ex.Message);
                error = "关机命令执行失败";
                errorStamp = DateTime.Now;
            }
        }
    }
}
