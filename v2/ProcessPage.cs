using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>进程页：按磁盘读写 / CPU / 内存排序，可结束进程。</summary>
    sealed class ProcessPage : Page
    {
        public override string Title { get { return "进程"; } }
        public override bool Scrollable { get { return true; } }

        int filter;                     // 0 全部 / 1 CPU / 2 内存 / 3 磁盘
        int selected = -1;
        int lastRow = -1;
        RectangleF rChips, rHead, rList, rFoot, rKill;
        readonly RectangleF[] rChip = new RectangleF[4];
        readonly string[] ChipNames = new string[] { "全部", "CPU", "内存", "磁盘" };
        string toast;
        DateTime toastStamp = DateTime.MinValue;
        bool iconHooked;

        void HookIcons()
        {
            if (iconHooked) return;
            iconHooked = true;
            ProcIcon.Init(delegate
            {
                try
                {
                    if (Host != null && Host.IsHandleCreated)
                        Host.BeginInvoke(new MethodInvoker(delegate { Host.Redraw(); }));
                }
                catch { }
            });
        }

        public override void Layout()
        {
            RectangleF v = Host.View;
            rChips = new RectangleF(v.X, v.Y, v.Width, Dpi.F(30));
            rHead = new RectangleF(v.X, rChips.Bottom + Dpi.F(10), v.Width, Dpi.F(30));
            rFoot = new RectangleF(v.X, v.Bottom - Dpi.F(46), v.Width, Dpi.F(46));
            rList = new RectangleF(v.X, rHead.Bottom, v.Width, rFoot.Y - rHead.Bottom - Dpi.F(6));
            rKill = new RectangleF(rFoot.Right - Dpi.F(96), rFoot.Y + Dpi.F(6), Dpi.F(96), Dpi.F(34));
        }

        List<Probe.ProcRow> Rows()
        {
            List<Probe.ProcRow> all;
            lock (Probe.Procs) { all = new List<Probe.ProcRow>(Probe.Procs); }
            if (filter == 1) all.Sort(delegate(Probe.ProcRow a, Probe.ProcRow b) { return b.Cpu.CompareTo(a.Cpu); });
            else if (filter == 2) all.Sort(delegate(Probe.ProcRow a, Probe.ProcRow b) { return b.MemMB.CompareTo(a.MemMB); });
            else if (filter == 3) all.Sort(delegate(Probe.ProcRow a, Probe.ProcRow b)
            { return (b.WriteBps + b.ReadBps).CompareTo(a.WriteBps + a.ReadBps); });
            return all;
        }

        DateTime lastFrame = DateTime.MinValue;

        /// <summary>由监控页三小卡跳进来时指定排序维度：0 全部 / 1 CPU / 2 内存 / 3 磁盘。</summary>
        public void SetFilter(int i)
        {
            if (i < 0 || i > 3) i = 0;
            filter = i;
            selected = -1;
            Scroll = 0;
        }

        public override bool HandAt(PointF p)
        {
            for (int i = 0; i < 4; i++)
                if (rChip[i].Width > 0 && rChip[i].Contains(p)) return true;
            return rKill.Contains(p) || rList.Contains(p);
        }

        /// <summary>列表数据每秒刷一次，没有逐帧动画，不必 60fps 空转。</summary>
        public override bool Busy
        {
            get { return (DateTime.Now - lastFrame).TotalMilliseconds > 700; }
        }

        public override void Draw(Graphics g, RectangleF v)
        {
            lastFrame = DateTime.Now;
            HookIcons();
            // 筛选
            float x = rChips.X;
            for (int i = 0; i < ChipNames.Length; i++)
            {
                Font f = i == filter ? Skin.FB(12f) : Skin.F(12f);
                SizeF sz = g.MeasureString(ChipNames[i], f, 400, StringFormat.GenericTypographic);
                RectangleF chip = new RectangleF(x, rChips.Y, sz.Width + Dpi.F(26), Dpi.F(28));
                rChip[i] = chip;
                if (i == filter) Theme.Fill(g, chip, Dpi.F(14), Skin.Sel);
                else Theme.Fill(g, chip, Dpi.F(14), Skin.Night > .5f ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(240, 241, 247));
                Skin.TextC(g, ChipNames[i], f, i == filter ? Skin.P1 : Skin.Ink2, chip);
                x = chip.Right + Dpi.F(8);
            }

            List<Probe.ProcRow> rows = Rows();

            // 表头
            Skin.TextL(g, "名称", Skin.F(11f), Skin.Ink3, new RectangleF(rHead.X + Dpi.F(40), rHead.Y, Dpi.F(196), rHead.Height));
            Skin.TextR(g, "CPU", Skin.F(11f), Skin.Ink3, new RectangleF(rHead.Right - Dpi.F(258), rHead.Y, Dpi.F(62), rHead.Height));
            Skin.TextR(g, "内存", Skin.F(11f), Skin.Ink3, new RectangleF(rHead.Right - Dpi.F(186), rHead.Y, Dpi.F(70), rHead.Height));
            Skin.TextR(g, "磁盘", Skin.F(11f), Skin.Ink3, new RectangleF(rHead.Right - Dpi.F(108), rHead.Y, Dpi.F(88), rHead.Height));

            // 列表
            Skin.CardBox(g, rList, Dpi.F(16));
            GraphicsState st = g.Save();
            using (System.Drawing.Drawing2D.GraphicsPath clip = Theme.Round(rList, Dpi.F(16)))
                g.SetClip(clip);

            float rowH = Dpi.F(32);
            float yy = rList.Y + Dpi.F(8) - Scroll;
            int cap = (int)((rList.Height - Dpi.F(16)) / rowH) + 1;
            int start = (int)(Scroll / rowH);
            for (int i = start; i < rows.Count && i < start + cap; i++)
            {
                Probe.ProcRow pr = rows[i];
                RectangleF row = new RectangleF(rList.X + Dpi.F(4), yy + (i - start) * rowH + Dpi.F((int)(0)), rList.Width - Dpi.F(8), rowH);
                row.Y = rList.Y + Dpi.F(6) + i * rowH - Scroll;

                if (i == selected) Theme.Fill(g, row, Dpi.F(8), Skin.Sel);
                else if (i == lastRow) Theme.Fill(g, row, Dpi.F(8), Skin.Night > .5f ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(245, 246, 250));

                Font fn = Skin.F(12.5f);
                // 应用图标：缓存里没有就先画个浅灰方块，后台取到后自然补上，行高不变不会跳
                RectangleF iconRect = new RectangleF(row.X + Dpi.F(12),
                    row.Y + (rowH - Dpi.F(16)) / 2f, Dpi.F(16), Dpi.F(16));
                Bitmap bi = ProcIcon.Get(pr.Path);
                if (bi != null) g.DrawImage(bi, iconRect);
                else
                {
                    using (SolidBrush b = new SolidBrush(Skin.Night > .5f
                        ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(222, 225, 234)))
                        g.FillRectangle(b, iconRect.X + Dpi.F(3), iconRect.Y + Dpi.F(3),
                            Dpi.F(10), Dpi.F(10));
                }
                RectangleF nameRect = new RectangleF(row.X + Dpi.F(36), row.Y, row.Width - Dpi.F(344), rowH);
                Skin.TextL(g, pr.Name, fn, Skin.Ink, nameRect);
                float nw = g.MeasureString(pr.Name, fn, 400, StringFormat.GenericTypographic).Width * 1.0f;
                Skin.TextL(g, pr.Pid.ToString(), Skin.F(10f), Skin.Ink3,
                    new RectangleF(nameRect.X + nw + Dpi.F(6), row.Y, Dpi.F(56), rowH));
                Skin.TextR(g, pr.Cpu.ToString("0.0") + " %", Skin.F(11.5f), Skin.Ink2,
                    new RectangleF(row.Right - Dpi.F(266), row.Y, Dpi.F(62), rowH));
                Skin.TextR(g, pr.MemMB >= 1024 ? (pr.MemMB / 1024).ToString("0.0") + " GB" : pr.MemMB.ToString("0") + " MB",
                    Skin.F(11.5f), Skin.Ink2, new RectangleF(row.Right - Dpi.F(192), row.Y, Dpi.F(70), rowH));
                Skin.TextR(g, Probe.SpeedText(pr.WriteBps + pr.ReadBps), Skin.F(11.5f), Skin.Ink2,
                    new RectangleF(row.Right - Dpi.F(116), row.Y, Dpi.F(88), rowH));
            }
            g.Restore(st);

            // 底部
            string s = toast != null && (DateTime.Now - toastStamp).TotalSeconds < 2.2
                     ? toast : rows.Count + " 个进程 · 选中后可直接结束";
            Skin.TextL(g, s, Skin.F(11.5f), Skin.Ink3,
                new RectangleF(rFoot.X + Dpi.F(4), rFoot.Y + Dpi.F(6), rFoot.Width - Dpi.F(120), rFoot.Height));

            bool can = selected >= 0 && selected < rows.Count;
            Color bc = can ? Skin.Red : (Skin.Night > .5f ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(226, 227, 234));
            Theme.Fill(g, rKill, Dpi.F(10), Theme.Alpha(bc, can ? 30 : 180));
            Skin.TextC(g, "结束进程", Skin.FB(12f), can ? Skin.Red : Skin.Ink3, rKill);

            ScrollMax = Math.Max(0, rows.Count * rowH + Dpi.F(16) - rList.Height);
            ClampScroll();
        }

        public override void OnDown(PointF p)
        {
            float x = rChips.X;
            for (int i = 0; i < ChipNames.Length; i++)
            {
                if (rChip[i].Contains(p)) { filter = i; Scroll = 0; return; }
            }

            if (rKill.Contains(p))
            {
                List<Probe.ProcRow> rows = Rows();
                if (selected >= 0 && selected < rows.Count)
                {
                    bool ok = Probe.Kill(rows[selected].Pid);
                    toast = ok ? "已结束 " + rows[selected].Name : "结束失败 · 需要管理员权限";
                    toastStamp = DateTime.Now;
                    if (ok) selected = -1;
                }
                return;
            }

            if (rList.Contains(p))
            {
                float rowH = Dpi.F(32);
                int idx = (int)((p.Y + Scroll - rList.Y - Dpi.F(6)) / rowH);
                List<Probe.ProcRow> rows = Rows();
                if (idx >= 0 && idx < rows.Count) selected = idx;
            }
        }

        public override void OnWheel(int delta, PointF p)
        {
            Scroll -= delta * 0.5f;
            ClampScroll();
        }
    }
}
