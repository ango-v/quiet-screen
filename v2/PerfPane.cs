using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace QuietScreen
{
    /// <summary>性能卡片视图：CPU / 内存 / 磁盘 / 网络 / GPU 的占用卡片 + 波形。
    /// 不是独立页面，嵌在「进程」页里当子页签用。</summary>
    sealed class PerfPane
    {
        readonly float[] cpuHist = new float[60];   // 0~100
        readonly float[] memHist = new float[60];   // 0~100
        readonly List<float[]> diskHist = new List<float[]>(); // 每盘活动率 0~100
        readonly List<float[]> nicHist = new List<float[]>();  // 每网卡总速率 Bps
        DateTime lastPush = DateTime.MinValue;
        DateTime lastFrame = DateTime.MinValue;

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
            float y = v.Y - scroll;
            float w = v.Width;
            float gap = Dpi.F(10);

            DrawCpu(g, new RectangleF(v.X, y, w, Dpi.F(128)));
            y += Dpi.F(128) + gap;
            DrawMem(g, new RectangleF(v.X, y, w, Dpi.F(128)));
            y += Dpi.F(128) + gap;

            List<Probe.DiskPerf> disks = SnapshotDisks();
            if (disks.Count == 0)
            {
                DrawDiskFallback(g, new RectangleF(v.X, y, w, Dpi.F(112)));
                y += Dpi.F(112) + gap;
            }
            else
            {
                for (int i = 0; i < disks.Count; i++)
                {
                    float[] h = i < diskHist.Count ? diskHist[i] : new float[60];
                    DrawDisk(g, new RectangleF(v.X, y, w, Dpi.F(112)), disks[i], i, h);
                    y += Dpi.F(112) + gap;
                }
            }

            List<Probe.NicPerf> nics = SnapshotNics();
            if (nics.Count == 0)
            {
                DrawNicFallback(g, new RectangleF(v.X, y, w, Dpi.F(112)));
                y += Dpi.F(112) + gap;
            }
            else
            {
                for (int i = 0; i < nics.Count; i++)
                {
                    float[] h = i < nicHist.Count ? nicHist[i] : new float[60];
                    DrawNic(g, new RectangleF(v.X, y, w, Dpi.F(112)), nics[i], h);
                    y += Dpi.F(112) + gap;
                }
            }

            string[] gpus = Probe.HwGpus == null ? new string[0] : Probe.HwGpus.ToArray();
            string[] vrams;
            lock (Probe.GpuVram) { vrams = Probe.GpuVram.ToArray(); }
            for (int i = 0; i < gpus.Length; i++)
            {
                string vram = i < vrams.Length ? vrams[i] : "";
                DrawGpu(g, new RectangleF(v.X, y, w, Dpi.F(76)), i, gpus[i], vram);
                y += Dpi.F(76) + gap;
            }

            y += Dpi.F(4);
            scrollMax = Math.Max(0, (y + scroll) - v.Bottom);
        }

        // ---------------- 卡片骨架 ----------------
        // 三层结构：小标题与说明（最轻）→ 大号主数值（最重）→ 明细行（中间），
        // 右边是带淡网格的走势区 —— 和监控页的卡片同一套层级。

        static void Base(Graphics g, RectangleF r)
        {
            using (Pen p = new Pen(Color.FromArgb(24, 128, 128, 150), 1f))
            {
                for (int i = 0; i <= 2; i++)
                {
                    float yy = r.Y + r.Height * i / 2f;
                    g.DrawLine(p, r.X, yy, r.Right, yy);
                }
            }
        }

        static void Chip(Graphics g, float x, float y, string word, Color c)
        {
            Font fc = Skin.F(10.5f);
            float cw = g.MeasureString(word, fc, 400, StringFormat.GenericTypographic).Width * 1.25f + Dpi.F(24);
            if (cw < Dpi.F(56)) cw = Dpi.F(56);
            RectangleF chip = new RectangleF(x, y, cw, Dpi.F(20));
            Theme.Fill(g, chip, Dpi.F(10), Theme.Alpha(c, 26));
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

        /// <summary>左侧「大号码 + 单位 + 负载胶囊」这一排，返回结束的 x。</summary>
        float BigPct(Graphics g, RectangleF r, float y, string num, float fontSize, float pct)
        {
            float pad = Dpi.F(16);
            Color c = LoadColor(pct);
            Font fb = Skin.NumB(Dpi.F(fontSize));
            RectangleF nr = new RectangleF(r.X + pad, y, Dpi.F(160), Dpi.F(fontSize + 12f));
            Skin.TextL(g, num, fb, c, nr);
            float nw = g.MeasureString(num, fb, 400, StringFormat.GenericTypographic).Width;

            Font fu = Skin.F(13f);
            Skin.TextL(g, "%", fu, Skin.Ink2,
                new RectangleF(nr.X + nw + Dpi.F(5), nr.Y + Dpi.F(fontSize * 0.46f), Dpi.F(30), Dpi.F(20)));
            float uw = g.MeasureString("%", fu, 400, StringFormat.GenericTypographic).Width;

            Chip(g, nr.X + nw + uw + Dpi.F(14), nr.Y + Dpi.F(fontSize * 0.34f), LevelWord(pct), c);
            return nr.X + nw + uw;
        }

        RectangleF Plot(RectangleF r)
        {
            float pad = Dpi.F(16);
            return new RectangleF(r.X + r.Width * 0.46f, r.Y + Dpi.F(20),
                                  r.Width * 0.50f - pad, r.Height - Dpi.F(40));
        }

        // ---------------- CPU ----------------
        void DrawCpu(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "CPU", Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(12), Dpi.F(80), Dpi.F(14)));

            string name = Fit(g, Probe.CpuName, Skin.F(10.5f), r.Width * 0.46f);
            if (name.Length > 0)
                Skin.TextR(g, name, Skin.F(10.5f), Skin.Ink3,
                    new RectangleF(r.Right - pad - r.Width * 0.46f, r.Y + Dpi.F(12), r.Width * 0.46f, Dpi.F(14)));

            BigPct(g, r, r.Y + Dpi.F(28), Probe.CpuPct.ToString("0"), 34f, Probe.CpuPct);

            string ghz = CpuGHz();
            string sub = ghz + (Probe.Cores > 0 ? (ghz.Length > 0 ? " · " : "") + Probe.Cores + " 核" : "");
            Skin.TextL(g, sub, Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(82), r.Width * 0.42f, Dpi.F(18)));

            RectangleF plot = Plot(r);
            Base(g, plot);
            SparkNorm(g, plot, cpuHist, 100f, LoadColor(Probe.CpuPct));
        }

        string CpuGHz()
        {
            if (Probe.CpuMHz <= 0) return "";
            return (Probe.CpuMHz / 1000.0).ToString("0.00") + " GHz";
        }

        // ---------------- 内存 ----------------
        void DrawMem(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "内存", Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(12), Dpi.F(80), Dpi.F(14)));
            Skin.TextR(g, "共 " + Probe.MemTotalGB.ToString("0") + " GB", Skin.F(10.5f), Skin.Ink3,
                new RectangleF(r.Right - pad - Dpi.F(160), r.Y + Dpi.F(12), Dpi.F(160), Dpi.F(14)));

            BigPct(g, r, r.Y + Dpi.F(28), Probe.MemPct.ToString("0"), 34f, Probe.MemPct);

            Skin.TextL(g, "已用 " + Probe.MemUsedGB.ToString("0.0") + " / " + Probe.MemTotalGB.ToString("0") + " GB",
                Skin.F(11.5f), Skin.Ink2, new RectangleF(r.X + pad, r.Y + Dpi.F(82), r.Width * 0.42f, Dpi.F(18)));

            RectangleF plot = Plot(r);
            Base(g, plot);
            SparkNorm(g, plot, memHist, 100f, LoadColor(Probe.MemPct));
        }

        // ---------------- 磁盘 ----------------
        void DrawDisk(Graphics g, RectangleF r, Probe.DiskPerf d, int idx, float[] hist)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);

            Skin.TextL(g, DiskLabel(d.Name, idx), Skin.F(11f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(12), r.Width * 0.42f, Dpi.F(14)));

            BigPct(g, r, r.Y + Dpi.F(28), d.Active.ToString("0"), 28f, d.Active);

            Skin.TextL(g, "读取 " + Probe.SpeedText(d.ReadBps) + " · 写入 " + Probe.SpeedText(d.WriteBps),
                Skin.F(11.5f), Skin.Ink2, new RectangleF(r.X + pad, r.Y + Dpi.F(74), r.Width * 0.42f, Dpi.F(18)));

            RectangleF plot = Plot(r);
            Base(g, plot);
            SparkNorm(g, plot, hist, 100f, LoadColor(d.Active));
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

        void DrawDiskFallback(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "磁盘", Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(12), Dpi.F(120), Dpi.F(14)));
            Skin.TextL(g, "读取 " + Probe.SpeedText(Probe.DiskReadBps) + " · 写入 " + Probe.SpeedText(Probe.DiskWriteBps),
                Skin.F(16f), Skin.Ink, new RectangleF(r.X + pad, r.Y + Dpi.F(34), r.Width - pad * 2, Dpi.F(26)));
            Skin.TextL(g, "系统未提供分盘活动率，显示全盘读写", Skin.F(10.5f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(74), r.Width - pad * 2, Dpi.F(16)));
        }

        // ---------------- 网络 ----------------
        void DrawNic(Graphics g, RectangleF r, Probe.NicPerf n, float[] hist)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            string label = NicLabel(n.Name);
            Skin.TextL(g, label, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(12), r.Width * 0.42f, Dpi.F(14)));
            string full = (label == n.Name) ? "" : Fit(g, n.Name, Skin.F(10f), r.Width * 0.46f);
            if (full.Length > 0)
                Skin.TextR(g, full, Skin.F(10f), Skin.Ink3,
                    new RectangleF(r.Right - pad - r.Width * 0.46f, r.Y + Dpi.F(12), r.Width * 0.46f, Dpi.F(14)));

            // 主线：下行（接收）大号；次线：上行（发送）
            Font fb = Skin.NumB(Dpi.F(24));
            string recv = "↓ " + Probe.SpeedText(n.RecvBps);
            RectangleF nr = new RectangleF(r.X + pad, r.Y + Dpi.F(30), r.Width * 0.42f, Dpi.F(34));
            Skin.TextL(g, recv, fb, Skin.P1, nr);
            Skin.TextL(g, "↑ " + Probe.SpeedText(n.SendBps), Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(72), r.Width * 0.42f, Dpi.F(18)));

            RectangleF plot = Plot(r);
            Base(g, plot);
            SparkNorm(g, plot, hist, 131072f, Skin.P1);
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
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            string label = NicLabel(Probe.NetName);
            Skin.TextL(g, label, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(12), r.Width * 0.42f, Dpi.F(14)));
            Font fb = Skin.NumB(Dpi.F(24));
            Skin.TextL(g, "↓ " + Probe.SpeedText(Probe.DownBps), fb, Skin.P1,
                new RectangleF(r.X + pad, r.Y + Dpi.F(30), r.Width * 0.42f, Dpi.F(34)));
            Skin.TextL(g, "↑ " + Probe.SpeedText(Probe.UpBps), Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(72), r.Width * 0.42f, Dpi.F(18)));
        }

        // ---------------- GPU ----------------
        void DrawGpu(Graphics g, RectangleF r, int idx, string name, string vram)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "GPU " + idx, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(12), Dpi.F(90), Dpi.F(14)));
            if (vram.Length > 0)
                Skin.TextR(g, "显存 " + vram, Skin.F(10.5f), Skin.Ink3,
                    new RectangleF(r.Right - pad - Dpi.F(160), r.Y + Dpi.F(12), Dpi.F(160), Dpi.F(14)));
            Skin.TextL(g, Fit(g, name, Skin.F(13f), r.Width - pad * 2), Skin.F(13f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(34), r.Width - pad * 2, Dpi.F(22)));
        }

        // ---------------- 通用 ----------------
        static void SparkNorm(Graphics g, RectangleF r, float[] data, float floor, Color c)
        {
            int n = data.Length;
            float max = floor;
            for (int i = 0; i < n; i++) if (data[i] > max) max = data[i];
            if (max <= 0) max = 1;
            float[] norm = new float[n];
            for (int i = 0; i < n; i++)
            {
                float v = data[i] / max;
                norm[i] = v > 1f ? 1f : (v < 0f ? 0f : v);
            }
            Skin.Spark(g, r, norm, c, true, true);
        }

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