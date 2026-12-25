using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace QuietScreen
{
    /// <summary>性能页：CPU / 内存 / 磁盘 / 网络 / GPU 的占用卡片 + 波形。</summary>
    sealed class PerfPage : Page
    {
        public override string Title { get { return "性能"; } }
        public override bool Scrollable { get { return true; } }

        readonly float[] cpuHist = new float[60];   // 0~100
        readonly float[] memHist = new float[60];   // 0~100
        readonly List<float[]> diskHist = new List<float[]>(); // 每盘活动率 0~100
        readonly List<float[]> nicHist = new List<float[]>();  // 每网卡总速率 Bps
        DateTime lastPush = DateTime.MinValue;
        DateTime lastFrame = DateTime.MinValue;

        public override bool Busy
        {
            get { return (DateTime.Now - lastFrame).TotalMilliseconds > 900; }
        }

        public override void OnTick()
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

        public override void Draw(Graphics g, RectangleF v)
        {
            lastFrame = DateTime.Now;
            float y = v.Y - Scroll;
            float w = v.Width;
            float gap = Dpi.F(10);

            DrawCpu(g, new RectangleF(v.X, y, w, Dpi.F(120)));
            y += Dpi.F(120) + gap;
            DrawMem(g, new RectangleF(v.X, y, w, Dpi.F(120)));
            y += Dpi.F(120) + gap;

            List<Probe.DiskPerf> disks = SnapshotDisks();
            if (disks.Count == 0)
            {
                DrawDiskFallback(g, new RectangleF(v.X, y, w, Dpi.F(96)));
                y += Dpi.F(96) + gap;
            }
            else
            {
                for (int i = 0; i < disks.Count; i++)
                {
                    float[] h = i < diskHist.Count ? diskHist[i] : new float[60];
                    DrawDisk(g, new RectangleF(v.X, y, w, Dpi.F(96)), disks[i], i, h);
                    y += Dpi.F(96) + gap;
                }
            }

            List<Probe.NicPerf> nics = SnapshotNics();
            if (nics.Count == 0)
            {
                DrawNicFallback(g, new RectangleF(v.X, y, w, Dpi.F(96)));
                y += Dpi.F(96) + gap;
            }
            else
            {
                for (int i = 0; i < nics.Count; i++)
                {
                    float[] h = i < nicHist.Count ? nicHist[i] : new float[60];
                    DrawNic(g, new RectangleF(v.X, y, w, Dpi.F(96)), nics[i], h);
                    y += Dpi.F(96) + gap;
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
            ScrollMax = Math.Max(0, (y + Scroll) - v.Bottom);
            ClampScroll();
        }

        // ---------------- CPU ----------------
        void DrawCpu(Graphics g, RectangleF r)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "CPU", Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(11), Dpi.F(120), Dpi.F(14)));

            string name = Fit(g, Probe.CpuName, Skin.F(10f), r.Width * 0.34f);
            if (name.Length > 0)
                Skin.TextR(g, name, Skin.F(10f), Skin.Ink3,
                    new RectangleF(r.Right - pad - r.Width * 0.34f, r.Y + Dpi.F(11), r.Width * 0.34f, Dpi.F(14)));

            Color c = LoadColor(Probe.CpuPct);
            string pct = Probe.CpuPct.ToString("0");
            Font fb = Skin.NumB(Dpi.F(32));
            RectangleF nr = new RectangleF(r.X + pad, r.Y + Dpi.F(28), Dpi.F(110), Dpi.F(42));
            Skin.TextL(g, pct, fb, c, nr);
            float nw = g.MeasureString(pct, fb).Width;
            Skin.TextL(g, "%", Skin.F(13f), Skin.Ink2,
                new RectangleF(nr.X + nw + Dpi.F(4), nr.Y + Dpi.F(15), Dpi.F(30), Dpi.F(20)));

            string sub = CpuGHz() + (Probe.Cores > 0 ? " · " + Probe.Cores + " 核" : "");
            Skin.TextL(g, sub, Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(78), r.Width * 0.4f, Dpi.F(18)));

            RectangleF plot = new RectangleF(r.X + r.Width * 0.46f, r.Y + Dpi.F(16),
                                             r.Width * 0.50f - pad, r.Height - Dpi.F(32));
            SparkNorm(g, plot, cpuHist, 100f, c);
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
            Skin.TextL(g, "内存", Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(11), Dpi.F(120), Dpi.F(14)));

            Color c = LoadColor(Probe.MemPct);
            string big = Probe.MemUsedGB.ToString("0.0") + " / " + Probe.MemTotalGB.ToString("0") + " GB";
            Font fb = Skin.NumB(Dpi.F(22));
            RectangleF nr = new RectangleF(r.X + pad, r.Y + Dpi.F(28), r.Width * 0.42f, Dpi.F(32));
            Skin.TextL(g, big, fb, c, nr);

            Skin.TextL(g, "已用 " + Probe.MemPct.ToString("0") + " %", Skin.F(11.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(76), r.Width * 0.4f, Dpi.F(18)));

            RectangleF plot = new RectangleF(r.X + r.Width * 0.46f, r.Y + Dpi.F(16),
                                             r.Width * 0.50f - pad, r.Height - Dpi.F(32));
            SparkNorm(g, plot, memHist, 100f, c);
        }

        // ---------------- 磁盘 ----------------
        void DrawDisk(Graphics g, RectangleF r, Probe.DiskPerf d, int idx, float[] hist)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);

            string label = DiskLabel(d.Name, idx);
            Skin.TextL(g, label, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(10), r.Width * 0.42f, Dpi.F(14)));

            Color c = LoadColor(d.Active);
            string pct = d.Active.ToString("0");
            Font fb = Skin.NumB(Dpi.F(26));
            RectangleF nr = new RectangleF(r.X + pad, r.Y + Dpi.F(26), Dpi.F(90), Dpi.F(36));
            Skin.TextL(g, pct, fb, c, nr);
            float nw = g.MeasureString(pct, fb).Width;
            Skin.TextL(g, "%", Skin.F(12f), Skin.Ink2,
                new RectangleF(nr.X + nw + Dpi.F(4), nr.Y + Dpi.F(12), Dpi.F(28), Dpi.F(18)));

            string io = "读 " + Probe.SpeedText(d.ReadBps) + " · 写 " + Probe.SpeedText(d.WriteBps);
            Skin.TextL(g, io, Skin.F(10.5f), Skin.Ink2,
                new RectangleF(r.X + pad, r.Y + Dpi.F(66), r.Width * 0.42f, Dpi.F(16)));

            RectangleF plot = new RectangleF(r.X + r.Width * 0.46f, r.Y + Dpi.F(14),
                                             r.Width * 0.50f - pad, r.Height - Dpi.F(28));
            SparkNorm(g, plot, hist, 100f, c);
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
            Skin.TextL(g, "磁盘", Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(10), Dpi.F(120), Dpi.F(14)));
            string io = "读 " + Probe.SpeedText(Probe.DiskReadBps) + " · 写 " + Probe.SpeedText(Probe.DiskWriteBps);
            Skin.TextL(g, io, Skin.F(13f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(32), r.Width - pad * 2, Dpi.F(24)));
            Skin.TextL(g, "系统未提供分盘活动率，显示全盘读写", Skin.F(10.5f), Skin.Ink3,
                new RectangleF(r.X + pad, r.Y + Dpi.F(62), r.Width - pad * 2, Dpi.F(16)));
        }

        // ---------------- 网络 ----------------
        void DrawNic(Graphics g, RectangleF r, Probe.NicPerf n, float[] hist)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            string label = NicLabel(n.Name);
            Skin.TextL(g, label, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(10), r.Width * 0.42f, Dpi.F(14)));
            string full = (label == n.Name) ? "" : Fit(g, n.Name, Skin.F(10f), r.Width * 0.42f);
            if (full.Length > 0)
                Skin.TextL(g, full, Skin.F(10f), Skin.Ink3,
                    new RectangleF(r.X + pad, r.Y + Dpi.F(64), r.Width * 0.42f, Dpi.F(14)));

            string send = Probe.SpeedText(n.SendBps);
            string recv = Probe.SpeedText(n.RecvBps);
            string rate = "发送 " + send + " · 接收 " + recv;
            Skin.TextL(g, rate, Skin.F(12f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(32), r.Width * 0.42f, Dpi.F(20)));

            // 波形按发送+接收总量画
            RectangleF plot = new RectangleF(r.X + r.Width * 0.46f, r.Y + Dpi.F(14),
                                             r.Width * 0.50f - pad, r.Height - Dpi.F(28));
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
            Skin.TextL(g, Probe.NetName, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(10), r.Width * 0.42f, Dpi.F(14)));
            string rate = "发送 " + Probe.SpeedText(Probe.UpBps) + " · 接收 " + Probe.SpeedText(Probe.DownBps);
            Skin.TextL(g, rate, Skin.F(12f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(32), r.Width - pad * 2, Dpi.F(20)));
        }

        // ---------------- GPU ----------------
        void DrawGpu(Graphics g, RectangleF r, int idx, string name, string vram)
        {
            Skin.CardBox(g, r, Dpi.F(16));
            float pad = Dpi.F(16);
            Skin.TextL(g, "GPU " + idx, Skin.F(11f), Skin.Ink3, new RectangleF(r.X + pad, r.Y + Dpi.F(10), Dpi.F(90), Dpi.F(14)));
            if (vram.Length > 0)
                Skin.TextR(g, vram, Skin.F(11f), Skin.Ink2,
                    new RectangleF(r.Right - pad - Dpi.F(120), r.Y + Dpi.F(10), Dpi.F(120), Dpi.F(14)));
            Skin.TextL(g, Fit(g, name, Skin.F(12.5f), r.Width - pad * 2), Skin.F(12.5f), Skin.Ink,
                new RectangleF(r.X + pad, r.Y + Dpi.F(32), r.Width - pad * 2, Dpi.F(22)));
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

        public override void OnWheel(int delta, PointF p)
        {
            Scroll -= delta * 0.4f;
            ClampScroll();
        }
    }
}
