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
        public override bool WantsPerf { get { return sub == 1; } }

        int filter;                     // 0 全部 / 1 CPU / 2 内存 / 3 磁盘
        int selected = -1;
        int lastRow = -1;

        // 子页签：0 进程列表 / 1 性能卡片（同一个「进程」导航项里的两页，默认先看性能）
        int sub = 1;
        readonly PerfPane perf = new PerfPane();
        RectangleF rSub, rPerf;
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
            float segW = Math.Min(Dpi.F(200), v.Width);
            rSub = new RectangleF(v.X + (v.Width - segW) / 2f, v.Y + Dpi.F(2), segW, Dpi.F(32));
            float top = rSub.Bottom + Dpi.F(12);
            rChips = new RectangleF(v.X, top, v.Width, Dpi.F(30));
            rHead = new RectangleF(v.X, rChips.Bottom + Dpi.F(10), v.Width, Dpi.F(30));
            rFoot = new RectangleF(v.X, v.Bottom - Dpi.F(46), v.Width, Dpi.F(46));
            rList = new RectangleF(v.X, rHead.Bottom, v.Width, rFoot.Y - rHead.Bottom - Dpi.F(6));
            rKill = new RectangleF(rFoot.Right - Dpi.F(96), rFoot.Y + Dpi.F(6), Dpi.F(96), Dpi.F(34));
            rPerf = new RectangleF(v.X, top, v.Width, v.Bottom - top);
        }

        /// <summary>切到「性能」子页签（截图自检用）。</summary>
        public void ShowPerf()
        {
            sub = 1;
            Scroll = 0;
            ScrollMax = 0;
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
            sub = 0;
            Scroll = 0;
            ScrollMax = 0;
        }

        public override void OnTick()
        {
            if (sub == 1) perf.OnTick();
        }

        public override bool HandAt(PointF p)
        {
            if (rSub.Contains(p)) return true;
            if (sub == 1) return perf.HitFilter(p) > 0;
            for (int i = 0; i < 4; i++)
                if (rChip[i].Width > 0 && rChip[i].Contains(p)) return true;
            return rKill.Contains(p) || rList.Contains(p);
        }

        public override void OnMove(PointF p)
        {
            if (sub == 1) perf.SetHover(p);
        }

        /// <summary>从性能卡片跳到进程列表并按那一列排序（1 CPU / 2 内存 / 3 磁盘）。</summary>
        void JumpToProc(int f)
        {
            filter = f;
            sub = 0;
            selected = -1;
            lastRow = -1;
            Scroll = 0;
            ScrollMax = 0;
            perf.ClearHover();
            Probe.PerfActive = false;
        }

        /// <summary>自检用：点亮性能页某张可点卡片的悬停态。</summary>
        public void SelfTestPerfHover(int code)
        {
            sub = 1;
            perf.SelfTestHover(code);
        }

        /// <summary>自检用：照真实点击的路子（OnDown 命中测试）点一下某张可点卡片。</summary>
        public void SelfTestPerfClick(int code)
        {
            sub = 1;
            perf.SelfTestHover(code);
            PointF c = perf.CenterOf(code);
            if (c.X > -9000f) OnDown(c);
        }

        /// <summary>列表数据每秒刷一次，没有逐帧动画，不必 60fps 空转。</summary>
        public override bool Busy
        {
            get
            {
                if (sub == 1) return perf.Busy;
                return (DateTime.Now - lastFrame).TotalMilliseconds > 700;
            }
        }

        public override void Draw(Graphics g, RectangleF v)
        {
            lastFrame = DateTime.Now;
            Skin.Seg(g, rSub, new string[] { "性能", "进程" }, 1 - sub, false);
            if (sub == 1)
            {
                float sm;
                GraphicsState ps = g.Save();
                g.SetClip(rPerf);
                perf.Draw(g, rPerf, Scroll, out sm);
                g.Restore(ps);
                ScrollMax = sm;
                ClampScroll();
                return;
            }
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
            if (rSub.Contains(p))
            {
                // 左边是「性能」，右边是「进程」
                int ns = p.X < rSub.X + rSub.Width / 2f ? 1 : 0;
                if (ns != sub)
                {
                    sub = ns;
                    Scroll = 0;
                    ScrollMax = 0;
                    Probe.PerfActive = (sub == 1);
                    if (sub == 0) perf.ClearHover();
                }
                return;
            }
            if (sub == 1)
            {
                int f = perf.HitFilter(p);
                if (f > 0) JumpToProc(f);
                return;
            }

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
            Scroll -= delta * (sub == 1 ? 0.4f : 0.5f);
            ClampScroll();
        }

        // ---------------- 单行右键：系统原生菜单 ----------------
        const uint MF_STRING = 0x00000000;
        const uint MF_SEPARATOR = 0x00000800;
        const uint MF_GRAYED = 0x00000001;
        const uint TPM_RIGHTBUTTON = 0x0002;
        const uint TPM_NONOTIFY = 0x0080;
        const uint TPM_RETURNCMD = 0x0100;

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "AppendMenuW")]
        static extern bool AppendMenu(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string lpNewItem);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr hMenu);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct SHELLEXECUTEINFO
        {
            public int cbSize; public uint fMask; public IntPtr hwnd;
            public string lpVerb; public string lpFile; public string lpParameters; public string lpDirectory;
            public int nShow; public IntPtr hInstApp; public IntPtr lpIDList;
            public string lpClass; public IntPtr hkeyClass; public uint dwHotKey;
            public IntPtr hIcon; public IntPtr hProcess;
        }
        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool ShellExecuteExW(ref SHELLEXECUTEINFO info);

        // 这两条是 uxtheme 的未公开序号：让本进程弹出来的菜单用深色主题。
        // 系统明明是深色，原生菜单却还是白的，只有显式要求才会跟着变。
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#135")]
        static extern int SetPreferredAppMode(int mode);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#136")]
        static extern void FlushMenuThemes();

        public override bool OnRight(PointF p)
        {
            if (sub == 1) return false;
            if (!rList.Contains(p)) return false;

            float rowH = Dpi.F(32);
            int idx = (int)((p.Y + Scroll - rList.Y - Dpi.F(6)) / rowH);
            List<Probe.ProcRow> rows = Rows();
            if (idx < 0 || idx >= rows.Count) return false;

            selected = idx;
            ShowProcMenu(rows[idx]);
            return true;
        }

        void ShowProcMenu(Probe.ProcRow row)
        {
            IntPtr menu = IntPtr.Zero;
            IntPtr hwnd = Host == null ? IntPtr.Zero : Host.Handle;
            try
            {
                bool hasPath = !string.IsNullOrEmpty(row.Path);
                menu = CreatePopupMenu();
                AppendMenu(menu, MF_STRING, (IntPtr)1, "结束任务(&E)");
                AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
                AppendMenu(menu, hasPath ? MF_STRING : MF_STRING | MF_GRAYED, (IntPtr)2, "打开文件位置(&L)");
                AppendMenu(menu, MF_STRING, (IntPtr)3, "复制名称(&C)");
                AppendMenu(menu, MF_STRING, (IntPtr)4, "复制 PID(&P)");
                AppendMenu(menu, hasPath ? MF_STRING : MF_STRING | MF_GRAYED, (IntPtr)5, "复制路径(&A)");
                AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
                AppendMenu(menu, hasPath ? MF_STRING : MF_STRING | MF_GRAYED, (IntPtr)6, "查看属性(&R)");

                SetForegroundWindow(hwnd);
                Point pt = Cursor.Position;
                int prevMode = 1;
                try { prevMode = SetPreferredAppMode(2); FlushMenuThemes(); } catch { }
                int cmd = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY,
                                         pt.X, pt.Y, 0, hwnd, IntPtr.Zero);
                try { SetPreferredAppMode(prevMode <= 0 ? 1 : prevMode); FlushMenuThemes(); } catch { }
                SendMessage(hwnd, 0x0000, IntPtr.Zero, IntPtr.Zero);
                DestroyMenu(menu);
                menu = IntPtr.Zero;

                switch (cmd)
                {
                    case 1:
                        {
                            bool ok = Probe.Kill(row.Pid);
                            toast = ok ? "已结束 " + row.Name : "结束失败 · 需要管理员权限";
                            toastStamp = DateTime.Now;
                            if (ok) selected = -1;
                        }
                        break;
                    case 2:
                        try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + row.Path + "\""); }
                        catch (Exception ex) { Log.I("reveal: " + ex.Message); }
                        break;
                    case 3:
                        TryCopy(row.Name);
                        break;
                    case 4:
                        TryCopy(row.Pid.ToString());
                        break;
                    case 5:
                        TryCopy(row.Path);
                        break;
                    case 6:
                        try
                        {
                            SHELLEXECUTEINFO si = new SHELLEXECUTEINFO();
                            si.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(SHELLEXECUTEINFO));
                            si.fMask = 0x0000000C;      // SEE_MASK_INVOKEIDLIST
                            si.hwnd = hwnd;
                            si.lpVerb = "properties";
                            si.lpFile = row.Path;
                            si.nShow = 1;
                            ShellExecuteExW(ref si);
                        }
                        catch (Exception ex) { Log.I("props: " + ex.Message); }
                        break;
                }
            }
            catch (Exception ex)
            {
                if (menu != IntPtr.Zero) { try { DestroyMenu(menu); } catch { } }
                Log.I("proc menu: " + ex.Message);
            }
        }

        void TryCopy(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            try { Clipboard.SetText(s); toast = "已复制"; toastStamp = DateTime.Now; }
            catch (Exception ex) { Log.I("clip: " + ex.Message); }
        }
    }
}
