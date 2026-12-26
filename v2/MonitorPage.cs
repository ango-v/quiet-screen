using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace QuietScreen
{
    /// <summary>监控页：实时传输 / 三小卡 / 走势 / 网络 / 活动进程 / 传完自动关机。</summary>
    sealed class MonitorPage : Page
    {
        public override string Title { get { return "监控"; } }
        public override bool Scrollable { get { return true; } }

        readonly float[] cpuHist = new float[60];
        readonly float[] diskHist = new float[60];
        int histN;
        int netN;
        DateTime lastPush = DateTime.MinValue;
        RectangleF rAuto, rToggle, rPubBtn, rSpeed;
        static bool autoAsked;

        public override void Layout()
        {
            // rAuto / rToggle / rSpeed / rPubBtn 都在 Draw 里按内容位置重建（它们跟着滚动走），
            // 这里不再钉死在页面底部。
        }

        public override void OnTick()
        {
            if ((DateTime.Now - lastPush).TotalSeconds >= 1)
            {
                lastPush = DateTime.Now;
                for (int i = 0; i < 59; i++)
                {
                    cpuHist[i] = cpuHist[i + 1];
                    diskHist[i] = diskHist[i + 1];
                }
                cpuHist[59] = Probe.CpuPct;
                diskHist[59] = (float)(Probe.DiskWriteBps / 1048576.0);
                if (histN < 60) histN++;
                if (netN < 60) netN++;
            }
        }

        DateTime lastFrame = DateTime.MinValue;

        // 三小卡（磁盘 / CPU / 内存）是跳进程页的入口，这里记下它们的命中区
        readonly RectangleF[] rMini = new RectangleF[3];
        int hoverMini = -1;

        int MiniHit(PointF p)
        {
            for (int i = 0; i < 3; i++)
                if (rMini[i].Width > 0 && rMini[i].Contains(p)) return i;
            return -1;
        }

        public override bool HandAt(PointF p)
        {
            return MiniHit(p) >= 0 || rSpeed.Contains(p) || rPubBtn.Contains(p) || rAuto.Contains(p);
        }

        /// <summary>自检用：手动点亮某张卡的悬停态，方便截图验收。</summary>
        public void SelfTestHover(int i) { hoverMini = i; }

        public override void OnMove(PointF p)
        {
            int h = MiniHit(p);
            if (h != hoverMini) { hoverMini = h; Host.Redraw(); }
        }

        static void DrawGoArrow(Graphics g, RectangleF r, Color c)
        {
            using (Pen p = new Pen(c, Dpi.F(1.6f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawLine(p, r.X + Dpi.F(1), r.Bottom - Dpi.F(1), r.Right - Dpi.F(1), r.Y + Dpi.F(1));
                g.DrawLine(p, r.X + r.Width * 0.42f, r.Y + Dpi.F(1), r.Right - Dpi.F(1), r.Y + Dpi.F(1));
                g.DrawLine(p, r.Right - Dpi.F(1), r.Y + Dpi.F(1), r.Right - Dpi.F(1), r.Y + r.Height * 0.52f);
            }
        }

        /// <summary>
        /// 监控页的数据是 1 秒一采，曲线不做插值，所以不需要逐帧重画：
        /// 只在测速进行中（曲线每 150ms 长一格）逐帧画，其余每秒兜一帧。
        /// 滚动、点按钮都是即时 Invalidate，不依赖这里。
        /// </summary>
        public override bool Busy
        {
            get
            {
                if (Probe.SpeedBusy) return true;
                return (DateTime.Now - lastFrame).TotalMilliseconds > 900;
            }
        }

        public override void Draw(Graphics g, RectangleF v)
        {
            lastFrame = DateTime.Now;
            // 头一次打开监控页自动查一次公网信息，之后交给「刷新」按钮，不再偷偷联网
            if (!autoAsked)
            {
                autoAsked = true;
                if (string.IsNullOrEmpty(Probe.PubIp) && !Probe.PubBusy) Probe.FetchPublic();
            }
            float y = v.Y - Scroll;
            float w = v.Width;

            float gap = Dpi.F(10);
            bool wideNet = w >= Dpi.F(620);

            // 网络排在最前：公网 → 本机网络 → 测速，三张与「实时传输」同尺寸（146 高）
            DrawPublic(g, new RectangleF(v.X, y, w, Dpi.F(146)));
            y += Dpi.F(146) + gap;
            if (wideNet)
            {
                float hw = (w - gap) / 2f;
                DrawLocalNet(g, new RectangleF(v.X, y, hw, Dpi.F(146)));
                DrawSpeed(g, new RectangleF(v.X + hw + gap, y, hw, Dpi.F(146)));
                y += Dpi.F(146) + Dpi.F(12);
            }
            else
            {
                DrawLocalNet(g, new RectangleF(v.X, y, w, Dpi.F(146)));
                y += Dpi.F(146) + gap;
                DrawSpeed(g, new RectangleF(v.X, y, w, Dpi.F(146)));
                y += Dpi.F(146) + Dpi.F(12);
            }

            RectangleF rate = new RectangleF(v.X, y, w, Dpi.F(146));
            DrawRate(g, rate);
            y = rate.Bottom + Dpi.F(12);

            float mw = (w - gap * 2) / 3f;
            rMini[0] = new RectangleF(v.X, y, mw, Dpi.F(96));
            rMini[1] = new RectangleF(v.X + mw + gap, y, mw, Dpi.F(96));
            rMini[2] = new RectangleF(v.X + (mw + gap) * 2, y, mw, Dpi.F(96));
            DrawMini(g, rMini[0], "磁盘写入",
                     Probe.SpeedNum(Probe.DiskWriteBps), Probe.SpeedUnit(Probe.DiskWriteBps),
                     (float)(Probe.DiskWriteBps / (200.0 * 1048576.0)),
                     Color.FromArgb(18, 181, 201), null);
            DrawMini(g, rMini[1], "CPU",
                     Probe.CpuPct.ToString("0"), "%", Probe.CpuPct / 100f,
                     LoadColor(Probe.CpuPct), Probe.Cores + " 核");
            DrawMini(g, rMini[2],
                     "内存",
                     Probe.MemPct.ToString("0"), "%", Probe.MemPct / 100f,
                     LoadColor(Probe.MemPct),
                     Probe.MemUsedGB.ToString("0.0") + "/" + Probe.MemTotalGB.ToString("0") + "G");

            // 悬停：描边点亮 + 右上角一个「去进程页」的箭头，明示这三张卡能点
            if (hoverMini >= 0)
            {
                Theme.Stroke(g, rMini[hoverMini], Dpi.F(16), Theme.Alpha(Skin.Acc1, 230), 1.4f);
                DrawGoArrow(g, new RectangleF(rMini[hoverMini].Right - Dpi.F(22),
                                              rMini[hoverMini].Bottom - Dpi.F(24),
                                              Dpi.F(10), Dpi.F(10)), Skin.Acc1);
            }
            y += Dpi.F(96) + Dpi.F(12);

            RectangleF trend = new RectangleF(v.X, y, w, Dpi.F(140));
            DrawTrend(g, trend);
            y = trend.Bottom + Dpi.F(12);

            List<Probe.ProcRow> live = LiveRows();
            float liveH = Dpi.F(46) + Math.Max(1, live.Count) * Dpi.F(30) + Dpi.F(10);
            RectangleF card = new RectangleF(v.X, y, w, liveH);
            DrawLive(g, card, live);
            y = card.Bottom + Dpi.F(12);

            // 传完自动关机：跟着内容走的一张卡。
            // 以前是钉在页面底部的一条浮层，会永久压住网络卡最后一行，用户点不到也看不清。
            RectangleF auto = new RectangleF(v.X, y, w, Dpi.F(58));
            DrawAutoCard(g, auto);
            y = auto.Bottom + Dpi.F(14);

            // 注意：y 里已经减过 Scroll，这里必须加回来，否则 ScrollMax 会随 Scroll 增大而增大，
            // 形成"滚到底→上限变大→继续滚"的反馈，画面会一直抖
            ScrollMax = Math.Max(0, (y + Scroll) - v.Bottom);
            ClampScroll();
        }

        List<Probe.ProcRow> LiveRows()
        {
            // 没在下行就是空：以前没有读写进程时会硬塞三个进程进来，
            // 结果「没下载也永远显示有传输」，传完自动关机的判定也跟着废掉。
            if (Probe.DownBps < 131072) return new List<Probe.ProcRow>();
            List<Probe.ProcRow> all;
            lock (Probe.Procs) { all = new List<Probe.ProcRow>(Probe.Procs); }
            List<Probe.ProcRow> list = new List<Probe.ProcRow>();
            for (int i = 0; i < all.Count && list.Count < 4; i++)
            {
                if (all[i].WriteBps > 262144 || all[i].ReadBps > 262144) list.Add(all[i]);
            }
            return list;
        }

        // ---------------- 实时传输 ----------------
        void DrawRate(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);

            Skin.TextL(g, "下载 · 近 60 秒", Skin.F(11f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(11), Dpi.F(200), Dpi.F(14)));

            // 评价胶囊
            string lvl; Color lc;
            Judge(Probe.DownBps, out lvl, out lc);
            Font fc = Skin.F(10.5f);
            float cw = g.MeasureString(lvl, fc, 400, StringFormat.GenericTypographic).Width * 1.25f + Dpi.F(28);
            if (cw < Dpi.F(72)) cw = Dpi.F(72);
            RectangleF chip = new RectangleF(r.Right - pad - cw, r.Y + Dpi.F(9), cw, Dpi.F(20));
            Theme.Fill(g, chip, Dpi.F(10f), Theme.Alpha(lc, 26));
            Skin.TextC(g, lvl, fc, lc, chip);

            Font fb = Skin.NumB(Dpi.F(42));
            string num = Probe.SpeedNum(Probe.DownBps);
            RectangleF nr = new RectangleF(r.X + pad, r.Y + Dpi.F(28), Dpi.F(220), Dpi.F(52));
            Skin.TextL(g, num, fb, lc, nr);
            float nw = g.MeasureString(num, fb, 400, StringFormat.GenericTypographic).Width;
            Skin.TextL(g, Probe.SpeedUnit(Probe.DownBps), Skin.F(12f), Skin.Ink2,
                new RectangleF(nr.X + nw + Dpi.F(5), nr.Y + Dpi.F(24), Dpi.F(60), Dpi.F(20)));

            // 左下只留一行峰值：当前速度已经是上面的大字，重复写一遍反而吵
            Ico.Draw(g, "down", new RectangleF(r.X + pad, r.Y + Dpi.F(94), Dpi.F(13), Dpi.F(13)),
                Skin.Ink3, Dpi.F(1.5f));
            Skin.TextL(g, "峰值 " + Probe.SpeedText(PeakDown()), Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad + Dpi.F(18), r.Y + Dpi.F(93), Dpi.F(220), Dpi.F(16)));

            // 曲线
            RectangleF plot = new RectangleF(r.X + r.Width * 0.45f, r.Y + Dpi.F(20),
                                             r.Width * 0.5f - pad, Dpi.F(82));

            DrawBase(g, plot);
            LocalSpark(g, plot, Probe.DownHist, netN, Skin.P1);
        }

        static float PeakDown()
        {
            float max = 0f;
            for (int i = 0; i < Probe.DownHist.Length; i++)
                if (Probe.DownHist[i] > max) max = Probe.DownHist[i];
            return max;
        }

        /// <summary>从右往左生长的面积曲线：valid 表示已有多少秒数据。</summary>
        static void LocalSpark(Graphics g, RectangleF r, float[] data, int valid, Color c)
        {
            int n = data.Length;
            if (valid < 2 || valid > n) return;

            float max = 0f;
            for (int i = 0; i < n; i++) if (data[i] > max) max = data[i];
            if (max < 524288f) max = 524288f;      // 至少 0.5 MB/s 量程，空流量时贴底

            PointF[] pts = new PointF[valid];
            for (int k = 0; k < valid; k++)
            {
                int idx = n - valid + k;
                float x = r.Right - r.Width * (valid - 1 - k) / (float)(n - 1);
                float v = data[idx] / max;
                if (v > 1f) v = 1f;
                if (v < 0f) v = 0f;
                float y = r.Bottom - (r.Height - Dpi.F(3)) * v;
                pts[k] = new PointF(x, y);
            }

            if (valid >= 2)
            {
                GraphicsPath area = new GraphicsPath();
                area.AddLines(pts);
                area.AddLine(pts[valid - 1].X, r.Bottom, pts[0].X, r.Bottom);
                area.CloseFigure();
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new RectangleF(r.X, r.Y, Math.Max(r.Width, 2), Math.Max(r.Height, 2)),
                    Theme.Alpha(c, 62), Theme.Alpha(c, 0), 90f))
                    g.FillPath(b, area);
                area.Dispose();

                using (Pen pen = new Pen(c, Dpi.F(2f)))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, pts);
                }

                float rr = Dpi.F(3.2f);
                using (SolidBrush wb = new SolidBrush(Skin.Card))
                    g.FillEllipse(wb, pts[valid - 1].X - rr - Dpi.F(1.4f), pts[valid - 1].Y - rr - Dpi.F(1.4f),
                                  rr * 2 + Dpi.F(2.8f), rr * 2 + Dpi.F(2.8f));
                using (SolidBrush b = new SolidBrush(c))
                    g.FillEllipse(b, pts[valid - 1].X - rr, pts[valid - 1].Y - rr, rr * 2, rr * 2);
            }
        }

        static void Judge(double bps, out string lvl, out Color c)
        {
            if (bps >= 20.0 * 1048576) { lvl = "优 · 4K"; c = Skin.Ok; }
            else if (bps >= 5.0 * 1048576) { lvl = "良 · 1080p"; c = Color.FromArgb(75, 140, 255); }
            else if (bps >= 1.0 * 1048576) { lvl = "一般"; c = Color.FromArgb(255, 160, 60); }
            else if (bps > 65536) { lvl = "偏慢"; c = Color.FromArgb(255, 140, 75); }
            else { lvl = "空闲"; c = Skin.Ink3; }
        }

        /// <summary>曲线区的淡网格与零点基线。</summary>
        static void DrawBase(Graphics g, RectangleF r)
        {
            using (Pen p = new Pen(Color.FromArgb(26, 128, 128, 150), 1f))
            {
                for (int i = 0; i <= 2; i++)
                {
                    float y = r.Y + r.Height * i / 2f;
                    g.DrawLine(p, r.X, y, r.Right, y);
                }
            }
        }

        // ---------------- 三小卡 ----------------
        void DrawMini(Graphics g, RectangleF r, string label, string num, string unit,
                      float pct, Color bar, string right)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(14);
            Skin.TextL(g, label, Skin.F(10.5f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(11), r.Width - pad * 2, Dpi.F(14)));
            if (right != null)
                Skin.TextR(g, right, Skin.F(10f), Skin.Ink3,
                    new RectangleF(r.X + pad, r.Y + Dpi.F(11), r.Width - pad * 2, Dpi.F(14)));

            Font fb = Skin.NumB(Dpi.F(25));
            RectangleF nr = new RectangleF(r.X + pad, r.Y + Dpi.F(29), r.Width - pad * 2, Dpi.F(32));
            Skin.TextL(g, num, fb, bar, nr);
            float nw = g.MeasureString(num, fb, 400, StringFormat.GenericTypographic).Width;
            Skin.TextL(g, unit, Skin.F(11f), Skin.Ink2,
                new RectangleF(nr.X + nw + Dpi.F(4), nr.Y + Dpi.F(11), Dpi.F(56), Dpi.F(18)));

            RectangleF barR = new RectangleF(r.X + pad, r.Bottom - Dpi.F(18), r.Width - pad * 2, Dpi.F(4));
            Skin.Progress(g, barR, Math.Min(1f, pct), bar);
        }

        // ---------------- 负载走势 ----------------
        void DrawTrend(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "负载走势", Skin.F(12.5f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(12), Dpi.F(120), Dpi.F(18)));
            Skin.TextR(g, "最近 60 秒", Skin.F(10f), Skin.Ink3,
                new RectangleF(r.Right - pad - Dpi.F(100), r.Y + Dpi.F(12), Dpi.F(100), Dpi.F(18)));

            float rowsY = r.Y + Dpi.F(38);
            float rowH = Dpi.F(30);
            float labelW = Dpi.F(44);
            float valW = Dpi.F(70);

            TrendRow(g, r, rowsY, rowH, labelW, valW, pad, "CPU", cpuHist, 100f,
                     Color.FromArgb(75, 140, 255), Probe.CpuPct.ToString("0") + " %", LoadColor(Probe.CpuPct));
            TrendRow(g, r, rowsY + rowH, rowH, labelW, valW, pad, "磁盘", diskHist, 200f,
                     Color.FromArgb(18, 181, 201), Probe.SpeedText(Probe.DiskWriteBps),
                     Color.FromArgb(18, 181, 201));
            TrendRow(g, r, rowsY + rowH * 2, rowH, labelW, valW, pad, "上行", Probe.UpHist, 0f,
                     Color.FromArgb(255, 176, 103), Probe.SpeedText(Probe.UpBps),
                     SpeedColor((int)Math.Round(Probe.UpBps * 8 / 1000000.0)));
        }

        void TrendRow(Graphics g, RectangleF card, float y, float rowH, float labelW, float valW,
                      float pad, string label, float[] data, float fixedMax, Color c, string value, Color vc)
        {
            Skin.TextL(g, label, Skin.F(11f), Skin.Ink2,
                new RectangleF(card.X + pad, y, labelW, rowH));

            RectangleF plot = new RectangleF(card.X + pad + labelW, y + Dpi.F(8),
                                             card.Width - pad * 2 - labelW - valW - Dpi.F(8), rowH - Dpi.F(14));
            float[] norm = new float[data.Length];
            float max = fixedMax;
            if (max <= 0)
            {
                for (int i = 0; i < data.Length; i++) if (data[i] > max) max = data[i];
                if (max < 65536) max = 65536;
            }
            for (int i = 0; i < data.Length; i++)
            {
                float vv = data[i] / max;
                if (vv > 1f) vv = 1f;
                norm[i] = vv;
            }
            using (Pen p = new Pen(Color.FromArgb(26, 128, 128, 150), 1f))
                g.DrawLine(p, plot.X, plot.Bottom, plot.Right, plot.Bottom);
            Skin.Spark(g, plot, norm, c, false, false);
            Skin.TextR(g, value, Skin.F(11f), vc,
                new RectangleF(card.Right - pad - valW, y, valW, rowH));
        }

        // ---------------- 公网卡 ----------------
        void DrawPublic(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            bool wide = r.Width >= Dpi.F(620);
            bool has = !string.IsNullOrEmpty(Probe.PubIp);

            Skin.TextL(g, "公网 · 对外 IP", Skin.F(11f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(11), Dpi.F(180), Dpi.F(14)));
            rPubBtn = new RectangleF(r.Right - pad - Dpi.F(56), r.Y + Dpi.F(7), Dpi.F(56), Dpi.F(22));
            Theme.Fill(g, rPubBtn, Dpi.F(11), Skin.Pill);
            Skin.TextC(g, Probe.PubBusy ? "查询中" : "刷新", Skin.F(10.5f), Skin.P1, rPubBtn);

            RectangleF flag = new RectangleF(r.X + pad, r.Y + Dpi.F(34), Dpi.F(40), Dpi.F(26));

            string place = Probe.PubBusy ? "查询中…"
                         : (has ? Probe.PubCity
                                : (string.IsNullOrEmpty(Probe.PubErr) ? "点右上「刷新」查一次" : Probe.PubErr));
            Color pc = (has || Probe.PubBusy) ? Skin.Ink : Skin.Ink3;
            string ip = has ? Probe.PubIp : (Probe.PubBusy ? "…" : "—");
            string isp = has ? Probe.PubIsp : "";
            string asn = has ? Probe.PubAsn : "";
            string tz = has ? Probe.PubTz : "";

            if (wide)
            {
                flag = new RectangleF(r.X + pad, r.Y + Dpi.F(42), Dpi.F(48), Dpi.F(32));
                DrawFlag(g, flag, Probe.PubCc);
                Skin.TextL(g, place, Skin.F(16f), pc,
                    new RectangleF(flag.Right + Dpi.F(14), r.Y + Dpi.F(38), r.Width * 0.40f, Dpi.F(24)));
                Skin.TextL(g, isp, Skin.F(11f), Skin.Ink2,
                    new RectangleF(flag.Right + Dpi.F(14), r.Y + Dpi.F(72), r.Width * 0.40f, Dpi.F(16)));
                Skin.TextL(g, PubKindText(), Skin.F(10.5f), Skin.Ink3,
                    new RectangleF(flag.Right + Dpi.F(14), r.Y + Dpi.F(98), r.Width * 0.40f, Dpi.F(16)));

                Skin.TextR(g, ip, Skin.F(30f), has ? Skin.Ink : Skin.Ink3,
                    new RectangleF(r.Right - pad - Dpi.F(460), r.Y + Dpi.F(46), Dpi.F(460), Dpi.F(42)));
                string sub = asn;
                if (tz.Length > 0) sub = sub.Length == 0 ? tz : sub + " · " + tz;
                Skin.TextR(g, sub, Skin.F(11f), Skin.Ink3,
                    new RectangleF(r.Right - pad - Dpi.F(560), r.Y + Dpi.F(96), Dpi.F(560), Dpi.F(16)));
            }
            else
            {
                DrawFlag(g, flag, Probe.PubCc);
                Skin.TextL(g, place, Skin.F(13.5f), pc,
                    new RectangleF(flag.Right + Dpi.F(12), r.Y + Dpi.F(30),
                                   r.Width - pad * 2 - Dpi.F(60), Dpi.F(20)));
                Skin.TextL(g, ip, Skin.F(22f), has ? Skin.Ink : Skin.Ink3,
                    new RectangleF(r.X + pad, r.Y + Dpi.F(64), r.Width - pad * 2, Dpi.F(30)));
                Skin.TextL(g, isp + (asn.Length == 0 ? "" : "  " + asn), Skin.F(10.5f), Skin.Ink3,
                    new RectangleF(r.X + pad, r.Y + Dpi.F(98), r.Width - pad * 2, Dpi.F(16)));
                string tail = tz;
                if (tail.Length > 0 && PubKindText().Length > 0) tail += " · " + PubKindText();
                else if (tail.Length == 0) tail = PubKindText();
                Skin.TextL(g, tail, Skin.F(10.5f), Skin.Ink3,
                    new RectangleF(r.X + pad, r.Y + Dpi.F(120), r.Width - pad * 2, Dpi.F(16)));
            }
        }

        static string PubKindText()
        {
            if (string.IsNullOrEmpty(Probe.PubIp)) return "";
            return string.IsNullOrEmpty(Probe.PubKind) ? "" : Probe.PubKind;
        }

        // ---------------- 本机网络 ----------------
        void DrawLocalNet(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "本机网络", Skin.F(11f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(11), Dpi.F(120), Dpi.F(14)));
            // 链路速率也按快慢上色
            int link = LinkMbps();
            Skin.TextR(g, Probe.NetLink, Skin.F(11f), link > 0 ? SpeedColor(link) : Skin.Ink3,
                new RectangleF(r.Right - pad - Dpi.F(140), r.Y + Dpi.F(11), Dpi.F(140), Dpi.F(14)));
            float y = r.Y + Dpi.F(34);
            float lh = Dpi.F(26);
            NetRow(g, r, pad, y, "网卡", Probe.NetName);
            NetRow(g, r, pad, y + lh, "本地 IPv4", string.IsNullOrEmpty(Probe.NetIp) ? "未分配" : Probe.NetIp);
            NetRow(g, r, pad, y + lh * 2, "网关", string.IsNullOrEmpty(Probe.NetGw) ? "—" : Probe.NetGw);
            NetSpeedRow(g, r, pad, y + lh * 3);
        }

        static int LinkMbps()
        {
            string s = Probe.NetLink;
            if (string.IsNullOrEmpty(s)) return -1;
            int i = 0;
            while (i < s.Length && (s[i] < '0' || s[i] > '9')) i++;
            int j = i;
            while (j < s.Length && s[j] >= '0' && s[j] <= '9') j++;
            if (j <= i) return -1;
            int v;
            if (!int.TryParse(s.Substring(i, j - i), out v)) return -1;
            return s.IndexOf("Gbps") >= 0 ? v * 1000 : v;
        }

        /// <summary>「当前」这一行：下行、上行各自按快慢上色。</summary>
        void NetSpeedRow(Graphics g, RectangleF r, float pad, float y)
        {
            Skin.TextL(g, "当前", Skin.F(11.5f), Skin.Ink3,
                new RectangleF(r.X + pad, y, Dpi.F(70), Dpi.F(20)));
            int dM = (int)Math.Round(Probe.DownBps * 8 / 1000000.0);
            int uM = (int)Math.Round(Probe.UpBps * 8 / 1000000.0);
            string dt = Probe.SpeedText(Probe.DownBps);
            string ut = Probe.SpeedText(Probe.UpBps);
            Font ff = Skin.F(12f);
            // 右侧：↓ 速度（绿黄橙红）   ↑ 速度（绿黄橙红）
            string sUp = "↑ " + ut;
            string sDown = "↓ " + dt;
            float wUp = g.MeasureString(sUp, ff).Width;
            float wDown = g.MeasureString(sDown, ff).Width;
            float xRight = r.Right - pad;
            Skin.TextR(g, sUp, Skin.F(12f), SpeedColor(uM),
                new RectangleF(xRight - wUp - Dpi.F(2), y, wUp + Dpi.F(4), Dpi.F(20)));
            Skin.TextR(g, sDown, Skin.F(12f), SpeedColor(dM),
                new RectangleF(xRight - wUp - wDown - Dpi.F(14), y, wDown + Dpi.F(4), Dpi.F(20)));
        }

        // ---------------- 测速 ----------------
        void DrawSpeed(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "测速 · 下行峰值", Skin.F(11f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(11), Dpi.F(160), Dpi.F(14)));
            if (!Probe.SpeedBusy && Probe.SpeedAt > DateTime.MinValue)
                Skin.TextR(g, "上次 " + Probe.SpeedAt.ToString("HH:mm"), Skin.F(10f), Skin.Ink3,
                    new RectangleF(r.Right - pad - Dpi.F(90), r.Y + Dpi.F(11), Dpi.F(90), Dpi.F(14)));

            string big, note;
            Color bc = Skin.Ink, nc = Skin.Ink3;
            int shown = -1;   // 用来定颜色的那个速度
            if (Probe.SpeedBusy)
            {
                // 测速过程中用已采样的平均速度：数字会一路往上爬，颜色也跟着变
                shown = CurveAvg();
                if (shown > 0)
                {
                    bc = SpeedColor(shown);
                    nc = Skin.Ink2;
                    big = shown + " Mbps";
                    note = "测速中 · " + SpeedVerdict(shown);
                }
                else
                {
                    bc = Skin.Ink3;
                    big = "测速中";
                    note = "正在拉取样本，约 5 秒";
                }
            }
            else if (Probe.SpeedMbps > 0)
            {
                shown = Probe.SpeedMbps;
                bc = SpeedColor(shown);
                big = shown + " Mbps";
                note = SpeedVerdict(shown);
                nc = SpeedColor(shown);
            }
            else if (Probe.SpeedTried) { big = "失败"; bc = Color.FromArgb(255, 82, 54); note = "连不上测速源，检查网络后重试"; nc = bc; }
            else { big = "—"; bc = Skin.Ink3; note = "点下面按钮测一次下行"; }

            // 右边留给曲线，文字区不越过它
            float chartW = Math.Min(Dpi.F(136), r.Width * 0.36f);
            float textW = r.Width - pad * 2 - chartW - Dpi.F(10);
            RectangleF chart = new RectangleF(r.Right - pad - chartW, r.Y + Dpi.F(40),
                chartW, r.Height - Dpi.F(40) - Dpi.F(14));
            SpeedSpark(g, chart, bc);

            Skin.TextL(g, big, Skin.F(22f), bc,
                new RectangleF(r.X + pad, r.Y + Dpi.F(30), textW, Dpi.F(30)));
            Skin.TextL(g, note, Skin.F(10.5f), nc,
                new RectangleF(r.X + pad, r.Y + Dpi.F(62), textW + Dpi.F(6), Dpi.F(16)));

            rSpeed = new RectangleF(r.X + pad, r.Y + Dpi.F(104), Dpi.F(96), Dpi.F(28));
            Theme.Fill(g, rSpeed, Dpi.F(14), Theme.Alpha(Skin.P1, 34));
            Skin.TextC(g, Probe.SpeedBusy ? "测速中" : (Probe.SpeedTried ? "重新测速" : "开始测速"),
                Skin.F(10.5f), Skin.P1, rSpeed);
        }

        /// <summary>已采样点的平均值（跳过开头还没稳定的两格）。</summary>
        static int CurveAvg()
        {
            int sum = 0, cnt = 0;
            lock (Probe.SpeedCurve)
            {
                for (int i = 0; i < Probe.SpeedCurve.Count; i++)
                {
                    sum += Probe.SpeedCurve[i];
                    cnt++;
                }
            }
            if (cnt < 1) return -1;
            int v = sum / cnt;
            return v > 0 ? v : -1;
        }

        /// <summary>负载等级配色：越忙越红，CPU / 内存共用一套。</summary>
        static Color LoadColor(float pct)
        {
            if (pct < 50f) return Color.FromArgb(52, 199, 123);
            if (pct < 75f) return Color.FromArgb(245, 184, 64);
            if (pct < 90f) return Color.FromArgb(255, 140, 75);
            return Color.FromArgb(255, 82, 54);
        }

        /// <summary>速度分级配色：绿 → 黄 → 橙 → 红，一眼看出快慢。</summary>
        static Color SpeedColor(int mbps)
        {
            if (mbps >= 200) return Color.FromArgb(38, 208, 124);
            if (mbps >= 100) return Color.FromArgb(90, 200, 96);
            if (mbps >= 50) return Color.FromArgb(168, 200, 70);
            if (mbps >= 20) return Color.FromArgb(245, 184, 64);
            if (mbps >= 8) return Color.FromArgb(255, 140, 75);
            return Color.FromArgb(255, 82, 54);
        }

        /// <summary>测速曲线：测的过程中从左往右长，测完留着不动。</summary>
        static void SpeedSpark(Graphics g, RectangleF r, Color c)
        {
            int n;
            int[] data;
            lock (Probe.SpeedCurve)
            {
                n = Probe.SpeedCurve.Count;
                data = new int[n];
                Probe.SpeedCurve.CopyTo(data);
            }

            // 底纹：一条很淡的中线，保证空着的时候那块也不空
            using (Pen pen = new Pen(Theme.Alpha(Skin.Track, 150), Dpi.F(1f)))
            {
                pen.DashStyle = DashStyle.Dot;
                g.DrawLine(pen, r.X, r.Bottom - Dpi.F(1), r.Right, r.Bottom - Dpi.F(1));
            }
            if (n < 2) return;

            // 三点滑动平均：150 ms 一格，原始读数抖得像噪声，平滑后才是「一条线在跑」
            int[] sm = new int[n];
            for (int i = 0; i < n; i++)
            {
                int sum = data[i], cnt = 1;
                if (i > 0) { sum += data[i - 1]; cnt++; }
                if (i < n - 1) { sum += data[i + 1]; cnt++; }
                sm[i] = sum / cnt;
            }

            // 量程取九十分位，个别尖峰不会把整条曲线压扁
            int[] sorted = new int[n];
            Array.Copy(sm, sorted, n);
            Array.Sort(sorted);
            float max = sorted[(int)((n - 1) * 0.9)];
            if (max < 8f) max = 8f;
            max *= 1.12f;

            PointF[] pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float x = r.X + r.Width * i / (float)(n - 1);
                float v = sm[i] / max;
                if (v > 1f) v = 1f;
                if (v < 0f) v = 0f;
                pts[i] = new PointF(x, r.Bottom - (r.Height - Dpi.F(2)) * v);
            }

            GraphicsPath area = new GraphicsPath();
            area.AddLines(pts);
            area.AddLine(pts[n - 1].X, r.Bottom, pts[0].X, r.Bottom);
            area.CloseFigure();
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(r.X, r.Y, Math.Max(r.Width, 2), Math.Max(r.Height, 2)),
                Theme.Alpha(c, 66), Theme.Alpha(c, 0), 90f))
                g.FillPath(b, area);
            area.Dispose();

            using (Pen pen = new Pen(c, Dpi.F(1.8f)))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, pts);
            }

            float rr = Dpi.F(2.6f);
            using (SolidBrush wb = new SolidBrush(Skin.Card))
                g.FillEllipse(wb, pts[n - 1].X - rr - Dpi.F(1.4f), pts[n - 1].Y - rr - Dpi.F(1.4f),
                              rr * 2 + Dpi.F(2.8f), rr * 2 + Dpi.F(2.8f));
            using (SolidBrush b = new SolidBrush(c))
                g.FillEllipse(b, pts[n - 1].X - rr, pts[n - 1].Y - rr, rr * 2, rr * 2);
        }

        // ---------------- 国旗 ----------------
        // Windows 的字体不渲染 🇨🇳 这类区域指示符（只会蹦出 CN 两个字母），所以按国家码手绘。
        // 收录的是常见的几十面，没收录的画灰底 + 两位代码，不会出现空白格。
        static void FillRect(Graphics g, RectangleF r, Color c)
        {
            using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r);
        }

        static void Disc(Graphics g, RectangleF r, float k, Color c)
        {
            float d = r.Height * k;
            using (SolidBrush b = new SolidBrush(c))
                g.FillEllipse(b, r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
        }

        static void Star(Graphics g, float cx, float cy, float rad, Color c)
        {
            PointF[] pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                float rr = (i % 2 == 0) ? rad : rad * 0.42f;
                pts[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
            }
            using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, pts);
        }

        static void H3(Graphics g, RectangleF r, Color a, Color b, Color c2)
        {
            FillRect(g, new RectangleF(r.X, r.Y, r.Width, r.Height / 3f + 0.5f), a);
            FillRect(g, new RectangleF(r.X, r.Y + r.Height / 3f, r.Width, r.Height / 3f + 0.5f), b);
            FillRect(g, new RectangleF(r.X, r.Y + r.Height * 2f / 3f, r.Width, r.Height / 3f + 0.5f), c2);
        }

        static void V3(Graphics g, RectangleF r, Color a, Color b, Color c2)
        {
            FillRect(g, new RectangleF(r.X, r.Y, r.Width / 3f + 0.5f, r.Height), a);
            FillRect(g, new RectangleF(r.X + r.Width / 3f, r.Y, r.Width / 3f + 0.5f, r.Height), b);
            FillRect(g, new RectangleF(r.X + r.Width * 2f / 3f, r.Y, r.Width / 3f + 0.5f, r.Height), c2);
        }

        static void CrossFlag(Graphics g, RectangleF r, Color bg, Color line, float thick)
        {
            FillRect(g, r, bg);
            using (Pen p = new Pen(line, Math.Max(1f, r.Height * thick)))
            {
                g.DrawLine(p, r.X + r.Width * 0.34f, r.Y, r.X + r.Width * 0.34f, r.Bottom);
                g.DrawLine(p, r.X, r.Y + r.Height / 2f, r.Right, r.Y + r.Height / 2f);
            }
        }

        static void DrawFlag(Graphics g, RectangleF r, string cc)
        {
            // 新路子：Flags 里那张矢量指令表能画的，直接交给它（约 70 国）；
            // 表里没有的落回下面这套三色兜底，保证不会空一块。
            if (Flags.Draw(g, r, cc)) return;

            string c = (cc ?? "").Trim().ToUpperInvariant();
            Color red = Color.FromArgb(224, 32, 40);
            Color blue = Color.FromArgb(0, 45, 120);
            Color white = Color.White;

            GraphicsState st = g.Save();
            using (GraphicsPath clip = Theme.Round(r, Dpi.F(3.5f)))
            {
                g.SetClip(clip);
                FillRect(g, r, Color.FromArgb(226, 228, 236));

                if (c == "CN")
                {
                    FillRect(g, r, Color.FromArgb(238, 34, 43));
                    Color y = Color.FromArgb(255, 222, 0);
                    Star(g, r.X + r.Width * 0.22f, r.Y + r.Height * 0.30f, r.Height * 0.19f, y);
                    Star(g, r.X + r.Width * 0.45f, r.Y + r.Height * 0.15f, r.Height * 0.065f, y);
                    Star(g, r.X + r.Width * 0.52f, r.Y + r.Height * 0.31f, r.Height * 0.065f, y);
                    Star(g, r.X + r.Width * 0.47f, r.Y + r.Height * 0.53f, r.Height * 0.065f, y);
                    Star(g, r.X + r.Width * 0.33f, r.Y + r.Height * 0.70f, r.Height * 0.065f, y);
                }
                else if (c == "HK") { FillRect(g, r, Color.FromArgb(238, 34, 43)); Disc(g, r, 0.34f, white); }
                else if (c == "MO") { FillRect(g, r, Color.FromArgb(0, 138, 92)); Disc(g, r, 0.30f, white); }
                else if (c == "TW")
                {
                    FillRect(g, r, red);
                    RectangleF q = new RectangleF(r.X, r.Y, r.Width * 0.52f, r.Height * 0.52f);
                    FillRect(g, q, blue);
                    Disc(g, q, 0.62f, white);
                }
                else if (c == "JP") { FillRect(g, r, white); Disc(g, r, 0.52f, Color.FromArgb(215, 30, 45)); }
                else if (c == "KR")
                {
                    FillRect(g, r, white);
                    float d = r.Height * 0.46f;
                    RectangleF up = new RectangleF(r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(205, 45, 60))) g.FillPie(b, up.X, up.Y, up.Width, up.Height, 180, 180);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(0, 70, 160))) g.FillPie(b, up.X, up.Y, up.Width, up.Height, 0, 180);
                }
                else if (c == "US")
                {
                    FillRect(g, r, white);
                    for (int i = 0; i < 7; i += 2)
                        FillRect(g, new RectangleF(r.X, r.Y + r.Height * i / 7f, r.Width, r.Height / 7f), red);
                    FillRect(g, new RectangleF(r.X, r.Y, r.Width * 0.42f, r.Height * 0.55f), blue);
                }
                else if (c == "GB")
                {
                    FillRect(g, r, Color.FromArgb(1, 33, 105));
                    using (Pen p = new Pen(white, Math.Max(1f, r.Height * 0.17f)))
                    {
                        g.DrawLine(p, r.X, r.Y, r.Right, r.Bottom);
                        g.DrawLine(p, r.Right, r.Y, r.X, r.Bottom);
                        g.DrawLine(p, r.X + r.Width / 2f, r.Y, r.X + r.Width / 2f, r.Bottom);
                        g.DrawLine(p, r.X, r.Y + r.Height / 2f, r.Right, r.Y + r.Height / 2f);
                    }
                    using (Pen p = new Pen(red, Math.Max(1f, r.Height * 0.08f)))
                    {
                        g.DrawLine(p, r.X + r.Width / 2f, r.Y, r.X + r.Width / 2f, r.Bottom);
                        g.DrawLine(p, r.X, r.Y + r.Height / 2f, r.Right, r.Y + r.Height / 2f);
                    }
                }
                else if (c == "DE") H3(g, r, Color.FromArgb(20, 20, 20), Color.FromArgb(210, 30, 40), Color.FromArgb(255, 206, 0));
                else if (c == "RU") H3(g, r, white, Color.FromArgb(0, 55, 145), Color.FromArgb(215, 35, 40));
                else if (c == "NL") H3(g, r, Color.FromArgb(200, 30, 45), white, Color.FromArgb(0, 60, 140));
                else if (c == "AT") H3(g, r, Color.FromArgb(200, 35, 45), white, Color.FromArgb(200, 35, 45));
                else if (c == "ES") H3(g, r, Color.FromArgb(198, 11, 30), Color.FromArgb(255, 196, 0), Color.FromArgb(198, 11, 30));
                else if (c == "HU") H3(g, r, Color.FromArgb(206, 41, 57), white, Color.FromArgb(71, 112, 80));
                else if (c == "BG") H3(g, r, white, Color.FromArgb(0, 150, 110), Color.FromArgb(214, 38, 50));
                else if (c == "PL") H3(g, r, white, white, Color.FromArgb(220, 20, 60));
                else if (c == "ID") H3(g, r, Color.FromArgb(206, 17, 38), white, white);
                else if (c == "SG") H3(g, r, Color.FromArgb(237, 47, 51), white, white);
                else if (c == "TH") H3(g, r, Color.FromArgb(165, 25, 45), white, Color.FromArgb(45, 70, 140));
                else if (c == "IN") H3(g, r, Color.FromArgb(255, 153, 51), white, Color.FromArgb(19, 136, 8));
                else if (c == "FR") V3(g, r, Color.FromArgb(0, 40, 130), white, Color.FromArgb(230, 40, 50));
                else if (c == "IT") V3(g, r, Color.FromArgb(0, 140, 70), white, Color.FromArgb(205, 40, 45));
                else if (c == "IE") V3(g, r, Color.FromArgb(0, 145, 95), white, Color.FromArgb(240, 130, 30));
                else if (c == "BE") V3(g, r, Color.FromArgb(20, 20, 20), Color.FromArgb(255, 210, 0), Color.FromArgb(210, 30, 40));
                else if (c == "RO") V3(g, r, Color.FromArgb(0, 45, 130), Color.FromArgb(255, 205, 0), Color.FromArgb(205, 30, 45));
                else if (c == "SE") CrossFlag(g, r, Color.FromArgb(0, 105, 170), Color.FromArgb(255, 205, 0), 0.16f);
                else if (c == "DK") CrossFlag(g, r, Color.FromArgb(200, 20, 45), white, 0.16f);
                else if (c == "FI") CrossFlag(g, r, white, Color.FromArgb(0, 80, 160), 0.18f);
                else if (c == "NO") CrossFlag(g, r, Color.FromArgb(200, 20, 45), white, 0.22f);
                else if (c == "IS") CrossFlag(g, r, Color.FromArgb(2, 82, 156), red, 0.18f);
                else if (c == "CH")
                {
                    FillRect(g, r, Color.FromArgb(215, 30, 45));
                    using (SolidBrush b = new SolidBrush(white))
                    {
                        g.FillRectangle(b, r.X + r.Width / 2f - r.Height * 0.07f, r.Y + r.Height * 0.22f, r.Height * 0.14f, r.Height * 0.56f);
                        g.FillRectangle(b, r.X + r.Width * 0.18f, r.Y + r.Height / 2f - r.Height * 0.07f, r.Width * 0.64f, r.Height * 0.14f);
                    }
                }
                else if (c == "CA")
                {
                    V3(g, r, Color.FromArgb(215, 30, 45), white, Color.FromArgb(215, 30, 45));
                    Disc(g, new RectangleF(r.X + r.Width * 0.28f, r.Y, r.Width * 0.44f, r.Height), 0.62f, Color.FromArgb(215, 30, 45));
                }
                else if (c == "BR")
                {
                    FillRect(g, r, Color.FromArgb(0, 155, 80));
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 205, 0)))
                        g.FillPolygon(b, new PointF[] {
                            new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.16f),
                            new PointF(r.X + r.Width * 0.86f, r.Y + r.Height * 0.5f),
                            new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.84f),
                            new PointF(r.X + r.Width * 0.14f, r.Y + r.Height * 0.5f) });
                    Disc(g, r, 0.34f, Color.FromArgb(0, 40, 130));
                }
                else if (c == "TR")
                {
                    FillRect(g, r, Color.FromArgb(227, 10, 23));
                    Disc(g, new RectangleF(r.X + r.Width * 0.08f, r.Y, r.Width * 0.62f, r.Height), 0.56f, white);
                    Disc(g, new RectangleF(r.X + r.Width * 0.20f, r.Y, r.Width * 0.62f, r.Height), 0.44f, Color.FromArgb(227, 10, 23));
                }
                else if (c == "VN")
                {
                    FillRect(g, r, Color.FromArgb(218, 37, 29));
                    Star(g, r.X + r.Width / 2f, r.Y + r.Height / 2f, r.Height * 0.27f, Color.FromArgb(255, 215, 0));
                }
                else if (c == "MY")
                {
                    FillRect(g, r, white);
                    for (int i = 0; i < 7; i += 2)
                        FillRect(g, new RectangleF(r.X, r.Y + r.Height * i / 7f, r.Width, r.Height / 7f), Color.FromArgb(206, 17, 38));
                    FillRect(g, new RectangleF(r.X, r.Y, r.Width * 0.45f, r.Height * 0.5f), Color.FromArgb(0, 40, 110));
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(206, 210, 220))) g.FillRectangle(b, r);
                    Skin.TextC(g, c.Length == 2 ? c : "··", Skin.F(8.5f), Color.FromArgb(110, 114, 128), r);
                }
                g.Restore(st);
            }
            using (Pen p = new Pen(Color.FromArgb(55, 0, 0, 0), Dpi.F(1)))
                g.DrawPath(p, Theme.Round(r, Dpi.F(3.5f)));
        }

        static string SpeedVerdict(int mbps)
        {
            if (mbps >= 300) return "极快 · 4K 秒开";
            if (mbps >= 100) return "流畅 · 4K 无压力";
            if (mbps >= 50) return "良好 · 4K 可看";
            if (mbps >= 20) return "够用 · 1080p 流畅";
            if (mbps >= 8) return "一般 · 1080p 可看";
            if (mbps >= 3) return "偏慢 · 720p 勉强";
            return "很慢 · 建议查网络";
        }

        void NetRow(Graphics g, RectangleF r, float pad, float y, string k, string v)
        {
            NetRow(g, r, pad, y, k, v, 0);
        }

        void NetRow(Graphics g, RectangleF r, float pad, float y, string k, string v, float reserve)
        {
            Skin.TextL(g, k, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, y, Dpi.F(70), Dpi.F(20)));
            Skin.TextR(g, v, Skin.F(11.5f), Skin.Ink,
                new RectangleF(r.X + pad + Dpi.F(70), y, r.Width - pad * 2 - Dpi.F(70) - reserve, Dpi.F(20)));
        }

        // ---------------- 活动进程 ----------------
        void DrawLive(Graphics g, RectangleF r, List<Probe.ProcRow> rows)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            bool downloading = Probe.DownBps >= 131072;
            string head = rows.Count > 0
                ? rows.Count + " 个应用正在接收数据"
                : (downloading ? "正在下载 · 未定位到具体应用" : "当前没有下载");
            Skin.TextL(g, head, Skin.F(12.5f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(12), Dpi.F(280), Dpi.F(18)));
            Skin.TextR(g, "写盘 + 读盘", Skin.F(10f), Skin.Ink3,
                new RectangleF(r.Right - pad - Dpi.F(80), r.Y + Dpi.F(12), Dpi.F(80), Dpi.F(18)));

            if (rows.Count == 0)
            {
                Skin.TextL(g, downloading ? "下行流量在动，但没落到某个应用的磁盘活动上"
                                          : "开始下载后，接收数据的应用会出现在这里",
                    Skin.F(11f), Skin.Ink3,
                    new RectangleF(r.X + pad, r.Y + Dpi.F(38), r.Width - pad * 2, Dpi.F(22)));
                return;
            }

            float y = r.Y + Dpi.F(40);
            for (int i = 0; i < rows.Count; i++)
            {
                Probe.ProcRow pr = rows[i];
                // 应用图标（跟进程列表同一套缓存）；图标还没取到时先画个彩色圆点占位
                RectangleF iconRect = new RectangleF(r.X + pad, y + Dpi.F(5), Dpi.F(16), Dpi.F(16));
                Bitmap bi = ProcIcon.Get(pr.Path);
                if (bi != null) g.DrawImage(bi, iconRect);
                else
                {
                    Color dot = i == 0 ? Skin.P1 : (i == 1 ? Color.FromArgb(63, 198, 240)
                                  : (i == 2 ? Color.FromArgb(255, 160, 103) : Skin.Ink3));
                    using (SolidBrush b = new SolidBrush(dot))
                        g.FillEllipse(b, r.X + pad + Dpi.F(5), y + Dpi.F(10), Dpi.F(6), Dpi.F(6));
                }
                Skin.TextL(g, pr.Name, Skin.F(12f), Skin.Ink,
                    new RectangleF(r.X + pad + Dpi.F(22), y, r.Width - pad * 2 - Dpi.F(126), Dpi.F(26)));
                Skin.TextR(g, Probe.SpeedText(pr.WriteBps + pr.ReadBps), Skin.F(11.5f), Skin.Ink2,
                    new RectangleF(r.Right - pad - Dpi.F(110), y, Dpi.F(110), Dpi.F(26)));
                y += Dpi.F(30);
            }
        }

        // ---------------- 传完自动关机（内容里的一张卡，跟着滚动） ----------------
        void DrawAutoCard(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "传完自动关机", Skin.F(12.5f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(11), Dpi.F(200), Dpi.F(18)));
            Skin.TextL(g, "下载静默 5 分钟即关机", Skin.F(10.5f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(31), Dpi.F(240), Dpi.F(16)));
            rToggle = new RectangleF(r.Right - pad - Dpi.F(38), r.Y + (r.Height - Dpi.F(22)) / 2f,
                                     Dpi.F(38), Dpi.F(22));
            Skin.Toggle(g, rToggle, AppState.AutoOffOnTransfer);
            rAuto = r;
        }

        public override void OnDown(PointF p)
        {
            // 三小卡是「谁在吃 CPU / 内存 / 磁盘」的入口，点一下直接跳进程页并按对应维度排序
            int mini = MiniHit(p);
            if (mini >= 0)
            {
                Host.GoProcess(mini == 0 ? 3 : (mini == 1 ? 1 : 2));
                return;
            }
            if (rSpeed.Contains(p))
            {
                if (!Probe.SpeedBusy) Probe.StartSpeedTest();
                Host.Redraw();
                return;
            }
            if (rPubBtn.Contains(p))
            {
                if (!Probe.PubBusy) Probe.FetchPublic();
                Host.Redraw();
                return;
            }
            if (rAuto.Contains(p))
            {
                AppState.AutoOffOnTransfer = !AppState.AutoOffOnTransfer;
                AppState.Save();
                Host.Redraw();
            }
        }

        public override void OnWheel(int delta, PointF p)
        {
            Scroll -= delta * 0.4f;
            ClampScroll();
        }
    }
}
