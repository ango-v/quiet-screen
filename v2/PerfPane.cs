using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace QuietScreen
{
    /// <summary>性能卡片视图：嵌在「进程」页里当子页签（「性能」在左）。
    /// 版式按卡片流排：CPU 大卡 + 内存，下面磁盘 / 网卡 / 显卡按行分格，尺寸有主次。</summary>
    sealed class PerfPane
    {
        readonly float[] cpuHist = new float[60];   // 0~100
        readonly float[] memHist = new float[60];   // 0~100
        readonly List<float[]> diskHist = new List<float[]>(); // 每盘活动率 0~100
        readonly List<float[]> nicHist = new List<float[]>();  // 每网卡总速率 Bps
        DateTime lastPush = DateTime.MinValue;
        DateTime lastFrame = DateTime.MinValue;

        // 可点卡片：点 CPU / 内存 / 磁盘 直接跳到「进程」子页并按那一列排序。
        // 矩形是上一帧画出来的窗口坐标（已含滚动偏移），命中测试直接拿它比。
        RectangleF hitCpu, hitMem, hitDiskFallback;
        readonly List<RectangleF> hitDisks = new List<RectangleF>();
        PointF hoverPt = new PointF(-9999f, -9999f);

        /// <summary>悬停位置（窗口坐标），由 ProcessPage.OnMove 喂进来；用来点亮可点卡片。</summary>
        public void SetHover(PointF p) { hoverPt = p; }
        public void ClearHover() { hoverPt = new PointF(-9999f, -9999f); }

        /// <summary>这一点落在哪张可跳转的卡片上：1 CPU / 2 内存 / 3 磁盘 / 0 不是。</summary>
        public int HitFilter(PointF p)
        {
            if (hitCpu.Contains(p)) return 1;
            if (hitMem.Contains(p)) return 2;
            if (hitDiskFallback.Width > 0 && hitDiskFallback.Contains(p)) return 3;
            for (int i = 0; i < hitDisks.Count; i++)
                if (hitDisks[i].Contains(p)) return 3;
            return 0;
        }

        /// <summary>某张可点卡片的中心点（要先画过一帧才有；自检用）。</summary>
        public PointF CenterOf(int code)
        {
            RectangleF r = RectangleF.Empty;
            if (code == 1) r = hitCpu;
            else if (code == 2) r = hitMem;
            else if (code == 3) r = hitDisks.Count > 0 ? hitDisks[0] : hitDiskFallback;
            if (r.Width <= 0) return new PointF(-9999f, -9999f);
            return new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f);
        }

        /// <summary>自检用：直接把悬停点放到某张可点卡片上。</summary>
        public void SelfTestHover(int code) { hoverPt = CenterOf(code); }

        public bool Busy
        {
            get { return (DateTime.Now - lastFrame).TotalMilliseconds > 900; }
        }

        public void OnTick()
        {
            if ((DateTime.Now - lastPush).TotalSeconds < 1) return;
            lastPush = DateTime.Now;

            Shift(cpuHist, Probe.CpuPct);
            Shift(memHist, Probe.MemPct);

            List<Probe.DiskPerf> disks = SnapshotDisks();
            Align(diskHist, disks.Count);
            for (int i = 0; i < disks.Count; i++) Shift(diskHist[i], disks[i].Active);

            List<Probe.NicPerf> nics = SnapshotNics();
            Align(nicHist, nics.Count);
            for (int i = 0; i < nics.Count; i++) Shift(nicHist[i], (float)(nics[i].SendBps + nics[i].RecvBps));
        }

        static void Shift(float[] a, float v)
        {
            for (int i = 0; i < a.Length - 1; i++) a[i] = a[i + 1];
            a[a.Length - 1] = v;
        }

        static void Align(List<float[]> h, int n)
        {
            while (h.Count < n) h.Add(new float[60]);
            if (h.Count > n) h.RemoveRange(n, h.Count - n);
        }

        static List<Probe.DiskPerf> SnapshotDisks()
        {
            lock (Probe.Disks) { return new List<Probe.DiskPerf>(Probe.Disks); }
        }

        static List<Probe.NicPerf> SnapshotNics()
        {
            lock (Probe.Nics) { return new List<Probe.NicPerf>(Probe.Nics); }
        }

        public void Draw(Graphics g, RectangleF v, float scroll, out float scrollMax)
        {
            lastFrame = DateTime.Now;
            hitCpu = RectangleF.Empty;
            hitMem = RectangleF.Empty;
            hitDiskFallback = RectangleF.Empty;
            hitDisks.Clear();
            float x0 = v.X, w = v.Width;
            float y = v.Y - scroll;
            float gap = Dpi.F(12);
            float w3 = (w - gap * 2f) / 3f;

            // 第一行：CPU 大卡（占两份）+ 内存
            float hHero = Dpi.F(164);
            RectangleF rc = new RectangleF(x0, y, w3 * 2f + gap, hHero);
            RectangleF rm = new RectangleF(x0 + w3 * 2f + gap * 2f, y, w3, hHero);
            hitCpu = rc;
            hitMem = rm;
            DrawCpu(g, rc, rc.Contains(hoverPt));
            DrawMem(g, rm, rm.Contains(hoverPt));
            y += hHero + gap;

            // 磁盘：三张一行
            float hDisk = Dpi.F(116);
            List<Probe.DiskPerf> disks = SnapshotDisks();
            if (disks.Count == 0)
            {
                RectangleF rfb = new RectangleF(x0, y, w, hDisk);
                hitDiskFallback = rfb;
                DrawDiskFallback(g, rfb, rfb.Contains(hoverPt));
                y += hDisk + gap;
            }
            else
            {
                for (int rowStart = 0; rowStart < disks.Count; rowStart += 3)
                {
                    int n = Math.Min(3, disks.Count - rowStart);
                    float cw = (w - gap * (n - 1)) / n;
                    for (int k = 0; k < n; k++)
                    {
                        int i = rowStart + k;
                        float[] h = i < diskHist.Count ? diskHist[i] : new float[60];
                        RectangleF rd = new RectangleF(x0 + k * (cw + gap), y, cw, hDisk);
                        hitDisks.Add(rd);
                        DrawDisk(g, rd, disks[i], i, h, rd.Contains(hoverPt));
                    }
                    y += hDisk + gap;
                }
            }

            // 网卡：两张一行
            float hNic = Dpi.F(104);
            List<Probe.NicPerf> nics = SnapshotNics();
            if (nics.Count == 0)
            {
                DrawNicFallback(g, new RectangleF(x0, y, w, hNic));
                y += hNic + gap;
            }
            else
            {
                for (int rowStart = 0; rowStart < nics.Count; rowStart += 2)
                {
                    int n = Math.Min(2, nics.Count - rowStart);
                    float cw = (w - gap * (n - 1)) / n;
                    for (int k = 0; k < n; k++)
                    {
                        int i = rowStart + k;
                        float[] h = i < nicHist.Count ? nicHist[i] : new float[60];
                        DrawNic(g, new RectangleF(x0 + k * (cw + gap), y, cw, hNic), nics[i], h);
                    }
                    y += hNic + gap;
                }
            }

            // 显卡：两张一行
            string[] gpus = Probe.HwGpus == null ? new string[0] : Probe.HwGpus.ToArray();
            string[] vrams;
            lock (Probe.GpuVram) { vrams = Probe.GpuVram.ToArray(); }
            float[] gpcts;
            lock (Probe.GpuPct) { gpcts = Probe.GpuPct.ToArray(); }
            float hGpu = Dpi.F(80);
            for (int rowStart = 0; rowStart < gpus.Length; rowStart += 2)
            {
                int n = Math.Min(2, gpus.Length - rowStart);
                float cw = (w - gap * (n - 1)) / n;
                for (int k = 0; k < n; k++)
                {
                    int i = rowStart + k;
                    string vram = i < vrams.Length ? vrams[i] : "";
                    DrawGpu(g, new RectangleF(x0 + k * (cw + gap), y, cw, hGpu), i, gpus[i], vram,
                        i < gpcts.Length ? gpcts[i] : -1f);
                }
                y += hGpu + gap;
            }

            scrollMax = Math.Max(0, (y + scroll) - v.Bottom);
        }

        // ---------------- 卡片样式 ----------------
        // 大圆角 + 上浅下深的微渐变 + 极细描边 + 轻阴影；数字用细体大字号，
        // 颜色只落在负载胶囊和走势线上，主数值保持白（墨）色。

        static void AppleCard(Graphics g, RectangleF r, float rad, bool hot = false)
        {
            Theme.Shadow(g, r, rad, Skin.Night > .5f ? (hot ? 62 : 44) : (hot ? 28 : 18), Dpi.F(hot ? 4f : 3f));
            Color top = Skin.Night > .5f ? Theme.Mix(Skin.Card, Color.White, hot ? 0.09f : 0.056f) : Skin.Card;
            Color bot = Skin.Night > .5f ? Theme.Mix(Skin.Card, Color.Black, 0.16f) : Theme.Mix(Skin.Card, Color.Black, 0.012f);
            using (GraphicsPath p = Theme.Round(r, rad))
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(r.X - 1, r.Y - 1, Math.Max(r.Width + 2, 2), Math.Max(r.Height + 2, 2)), top, bot, 90f))
                g.FillPath(b, p);
            if (hot)
                Theme.Stroke(g, r, rad, Color.FromArgb(180, Skin.Acc1), Dpi.F(1.4f));   // 悬停：主题色细描边，提示这张卡能点
            else
                Theme.Stroke(g, r, rad,
                    Skin.Night > .5f ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(14, 17, 20, 34), 1f);
        }

        void Chart(Graphics g, RectangleF r, float[] data, float floor, Color c, bool grid)
        {
            if (grid)
            {
                using (Pen p = new Pen(Color.FromArgb(18, 128, 128, 150), 1f))
                {
                    for (int i = 0; i <= 2; i++)
                    {
                        float yy = r.Y + r.Height * i / 2f;
                        g.DrawLine(p, r.X, yy, r.Right, yy);
                    }
                }
            }
            int n = data.Length;
            float max = floor;
            for (int i = 0; i < n; i++) if (data[i] > max) max = data[i];
            if (max <= 0) max = 1;
            float[] norm = new float[n];
            for (int i = 0; i < n; i++)
            {
                float val = data[i] / max;
                norm[i] = val > 1f ? 1f : (val < 0f ? 0f : val);
            }
            Skin.Spark(g, r, norm, c, true, true);
        }

        static void Chip(Graphics g, float x, float y, string word, Color c)
        {
            Font fc = Skin.F(10.5f);
            float cw = g.MeasureString(word, fc, 400, StringFormat.GenericTypographic).Width * 1.25f + Dpi.F(22);
            if (cw < Dpi.F(50)) cw = Dpi.F(50);
            RectangleF chip = new RectangleF(x, y, cw, Dpi.F(20));
            Theme.Fill(g, chip, Dpi.F(10), Theme.Alpha(c, 28));
            Skin.TextC(g, word, fc, c, chip);
        }

        static string LevelWord(float pct)
        {
            if (pct < 20f) return "空闲";
            if (pct < 50f) return "轻载";
            if (pct < 75f) return "中载";
            if (pct < 90f) return "高载";
            return "满载";
        }

        /// <summary>大号主数值（细体、主色）+ 小号 % 单位 + 负载胶囊。</summary>
        void BigPct(Graphics g, RectangleF r, float pad, float y, string num, float size, float pct)
        {
            Color c = LoadColor(pct);
            Font fb = Skin.NumL(Dpi.F(size));
            RectangleF nr = new RectangleF(r.X + pad, y, Dpi.F(size * 3f), Dpi.F(size + 8f));
            Skin.TextL(g, num, fb, Skin.Ink, nr);
            float nw = g.MeasureString(num, fb, 400, StringFormat.GenericTypographic).Width;

            Font fu = Skin.F(Math.Max(11.5f, size * 0.30f));
            Skin.TextL(g, "%", fu, Skin.Ink2,
                new RectangleF(nr.X + nw + Dpi.F(4), y + Dpi.F(size * 0.44f), Dpi.F(30), Dpi.F(size * 0.34f)));
            float uw = g.MeasureString("%", fu, 400, StringFormat.GenericTypographic).Width;

            Chip(g, nr.X + nw + uw + Dpi.F(14), y + Dpi.F(size * 0.38f), LevelWord(pct), c);
        }

        // ---------------- CPU（大卡） ----------------
        void DrawCpu(Graphics g, RectangleF r, bool hot)
        {
            AppleCard(g, r, Dpi.F(22), hot);
            float pad = Dpi.F(20);
            Skin.TextL(g, "CPU", Skin.F(11.5f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(16), Dpi.F(80), Dpi.F(15)));
            string name = Fit(g, Probe.CpuName, Skin.F(10.5f), r.Width * 0.44f);
            if (name.Length > 0)
                Skin.TextR(g, name, Skin.F(10.5f), Skin.Ink3,
                    new RectangleF(r.Right - pad - r.Width * 0.44f, r.Y + Dpi.F(16), r.Width * 0.44f, Dpi.F(15)));

            BigPct(g, r, pad, r.Y + Dpi.F(34), Probe.CpuPct.ToString("0"), 50f, Probe.CpuPct);

            string ghz = CpuGHz();
            string sub = ghz + (Probe.Cores > 0 ? (ghz.Length > 0 ? " · " : "") + Probe.Cores + " 核" : "");
            Skin.TextL(g, sub, Skin.F(12f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(100), r.Width * 0.40f, Dpi.F(18)));

            Chart(g, new RectangleF(r.X + r.Width * 0.46f, r.Y + Dpi.F(28), r.Width * 0.50f - pad, r.Height - Dpi.F(52)),
                  cpuHist, 100f, LoadColor(Probe.CpuPct), true);
        }

        string CpuGHz()
        {
            if (Probe.CpuMHz <= 0) return "";
            return (Probe.CpuMHz / 1000.0).ToString("0.00") + " GHz";
        }

        // ---------------- 内存 ----------------
        void DrawMem(Graphics g, RectangleF r, bool hot)
        {
            AppleCard(g, r, Dpi.F(22), hot);
            float pad = Dpi.F(18);
            Skin.TextL(g, "内存", Skin.F(11.5f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(16), Dpi.F(80), Dpi.F(15)));
            Skin.TextR(g, "共 " + Probe.MemTotalGB.ToString("0") + " GB", Skin.F(10.5f), Skin.Ink3,
                new RectangleF(r.Right - pad - Dpi.F(120), r.Y + Dpi.F(16), Dpi.F(120), Dpi.F(15)));

            BigPct(g, r, pad, r.Y + Dpi.F(36), Probe.MemPct.ToString("0"), 44f, Probe.MemPct);

            Skin.TextL(g, "已用 " + Probe.MemUsedGB.ToString("0.0") + " GB", Skin.F(12f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(94), r.Width - pad * 2, Dpi.F(18)));

            Chart(g, new RectangleF(r.X + pad, r.Bottom - Dpi.F(40), r.Width - pad * 2, Dpi.F(24)),
                  memHist, 100f, LoadColor(Probe.MemPct), false);
        }

        // ---------------- 磁盘 ----------------
        void DrawDisk(Graphics g, RectangleF r, Probe.DiskPerf d, int idx, float[] hist, bool hot)
        {
            AppleCard(g, r, Dpi.F(20), hot);
            float pad = Dpi.F(16);

            Skin.TextL(g, Fit(g, DiskLabel(d.Name, idx), Skin.F(11f), r.Width - pad * 2), Skin.F(11f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(14), r.Width - pad * 2, Dpi.F(16)));

            BigPct(g, r, pad, r.Y + Dpi.F(28), d.Active.ToString("0"), 30f, d.Active);

            Skin.TextL(g, "读 " + Probe.SpeedText(d.ReadBps) + " · 写 " + Probe.SpeedText(d.WriteBps),
                Skin.F(11f), Skin.Ink2, new RectangleF(r.X + pad, r.Y + Dpi.F(68), r.Width - pad * 2, Dpi.F(16)));

            Chart(g, new RectangleF(r.X + pad, r.Bottom - Dpi.F(30), r.Width - pad * 2, Dpi.F(18)),
                  hist, 100f, LoadColor(d.Active), false);
        }

        static string DiskLabel(string name, int idx)
        {
            // PerfDisk 实例名形如 "0 C: D:"：数字是物理盘号，后面是卷标。
            string vols = "";
            if (!string.IsNullOrEmpty(name))
            {
                int sp = name.IndexOf(' ');
                if (sp > 0) vols = name.Substring(sp + 1).Trim();
                if (vols.Length > 0) vols = " (" + vols + ")";
            }
            return "磁盘 " + idx + vols;
        }

        void DrawDiskFallback(Graphics g, RectangleF r, bool hot)
        {
            AppleCard(g, r, Dpi.F(20), hot);
            float pad = Dpi.F(18);
            Skin.TextL(g, "磁盘", Skin.F(11.5f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(14), Dpi.F(120), Dpi.F(16)));
            Skin.TextL(g, "读 " + Probe.SpeedText(Probe.DiskReadBps) + " · 写 " + Probe.SpeedText(Probe.DiskWriteBps),
                Skin.F(18f), Skin.Ink, new RectangleF(r.X + pad, r.Y + Dpi.F(38), r.Width - pad * 2, Dpi.F(28)));
            Skin.TextL(g, "系统未提供分盘活动率，显示全盘读写", Skin.F(11f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(76), r.Width - pad * 2, Dpi.F(16)));
        }

        // ---------------- 网络 ----------------
        void DrawNic(Graphics g, RectangleF r, Probe.NicPerf n, float[] hist)
        {
            AppleCard(g, r, Dpi.F(20));
            float pad = Dpi.F(18);
            string label = NicLabel(n.Name);
            Skin.TextL(g, label, Skin.F(11.5f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(14), r.Width * 0.42f, Dpi.F(16)));
            string full = (label == n.Name) ? "" : Fit(g, n.Name, Skin.F(10f), r.Width * 0.44f);
            if (full.Length > 0)
                Skin.TextR(g, full, Skin.F(10f), Skin.Ink3,
                    new RectangleF(r.Right - pad - r.Width * 0.44f, r.Y + Dpi.F(14), r.Width * 0.44f, Dpi.F(16)));

            Skin.TextL(g, "↓ " + Probe.SpeedText(n.RecvBps), Skin.NumL(Dpi.F(26f)), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(32), r.Width * 0.50f, Dpi.F(34)));
            Skin.TextL(g, "↑ " + Probe.SpeedText(n.SendBps), Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(70), r.Width * 0.50f, Dpi.F(18)));

            Chart(g, new RectangleF(r.X + r.Width * 0.52f, r.Y + Dpi.F(22), r.Width * 0.48f - pad, r.Height - Dpi.F(44)),
                  hist, 131072f, Skin.P1, true);
        }

        static string NicLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return "网络";
            if (name.IndexOf("Wi-Fi", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Wireless", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("WLAN", StringComparison.OrdinalIgnoreCase) >= 0) return "Wi-Fi";
            if (name.IndexOf("Ethernet", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("GbE", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("PCIe", StringComparison.OrdinalIgnoreCase) >= 0) return "以太网";
            return name;
        }

        void DrawNicFallback(Graphics g, RectangleF r)
        {
            AppleCard(g, r, Dpi.F(20));
            float pad = Dpi.F(18);
            Skin.TextL(g, NicLabel(Probe.NetName), Skin.F(11.5f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(14), r.Width * 0.42f, Dpi.F(16)));
            Skin.TextL(g, "↓ " + Probe.SpeedText(Probe.DownBps), Skin.NumL(Dpi.F(26f)), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(32), r.Width * 0.50f, Dpi.F(34)));
            Skin.TextL(g, "↑ " + Probe.SpeedText(Probe.UpBps), Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(70), r.Width * 0.50f, Dpi.F(18)));
        }

        // ---------------- GPU ----------------
        void DrawGpu(Graphics g, RectangleF r, int idx, string name, string vram, float pct)
        {
            AppleCard(g, r, Dpi.F(20));
            float pad = Dpi.F(18);
            Skin.TextL(g, "GPU " + idx, Skin.F(11.5f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(14), Dpi.F(90), Dpi.F(16)));
            if (vram.Length > 0)
                Skin.TextR(g, "显存 " + vram, Skin.F(10.5f), Skin.Ink3,
                    new RectangleF(r.Right - pad - Dpi.F(140), r.Y + Dpi.F(14), Dpi.F(140), Dpi.F(15)));

            // 右下：占用率（大号细体数字 + 小 %），名称让出位置自动省略
            float reserve = 0f;
            if (pct >= 0f)
            {
                string num = pct.ToString("0");
                Font fn = Skin.NumL(Dpi.F(26f));
                float nw = g.MeasureString(num, fn, 400, StringFormat.GenericTypographic).Width;
                Font fu = Skin.F(12f);
                float uw = g.MeasureString("%", fu, 400, StringFormat.GenericTypographic).Width;
                float right = r.Right - pad;
                Skin.TextL(g, "%", fu, Skin.Ink2,
                    new RectangleF(right - uw - Dpi.F(1), r.Y + Dpi.F(48), uw + Dpi.F(4), Dpi.F(18)));
                Skin.TextL(g, num, fn, Skin.Ink,
                    new RectangleF(right - uw - Dpi.F(4) - nw - Dpi.F(2), r.Y + Dpi.F(36), nw + Dpi.F(6), Dpi.F(34)));
                reserve = nw + uw + Dpi.F(14);
            }

            float nameW = r.Width - pad * 2 - reserve;
            Skin.TextL(g, Fit(g, name, Skin.F(14.5f), nameW), Skin.F(14.5f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(36), nameW, Dpi.F(24)));
        }

        // ---------------- 通用 ----------------
        static Color LoadColor(float pct)
        {
            if (pct < 50f) return Color.FromArgb(52, 199, 123);
            if (pct < 75f) return Color.FromArgb(245, 184, 64);
            if (pct < 90f) return Color.FromArgb(255, 140, 75);
            return Color.FromArgb(255, 82, 54);
        }

        static string Fit(Graphics g, string s, Font f, float maxW)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (g.MeasureString(s, f).Width <= maxW) return s;
            while (s.Length > 1 && g.MeasureString(s + "…", f).Width > maxW)
                s = s.Substring(0, s.Length - 1);
            return s + "…";
        }
    }
}