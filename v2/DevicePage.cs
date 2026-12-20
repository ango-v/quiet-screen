using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Management;
using System.Threading;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>设备页：麦克风 / 播放设备默认切换、显示器亮度、蓝牙只读列表。</summary>
    sealed class DevicePage : Page
    {
        public override string Title { get { return "设备"; } }
        public override bool Scrollable { get { return true; } }

        List<Audio.Endpoint> mics = new List<Audio.Endpoint>();
        List<Audio.Endpoint> spks = new List<Audio.Endpoint>();
        List<Brightness.Screen> screens = new List<Brightness.Screen>();
        List<string[]> bt = new List<string[]>();
        bool scanning;
        bool switching;
        DateTime lastScan = DateTime.MinValue;
        string toast;
        DateTime toastStamp = DateTime.MinValue;

        // 命中区域
        readonly List<KeyValuePair<RectangleF, int>> micHits = new List<KeyValuePair<RectangleF, int>>();
        readonly List<KeyValuePair<RectangleF, int>> spkHits = new List<KeyValuePair<RectangleF, int>>();
        readonly List<KeyValuePair<RectangleF, int>> briHits = new List<KeyValuePair<RectangleF, int>>();
        RectangleF rRefresh;
        int dragBri = -1;
        // 拖动亮度时的本地即时值：先上屏，再让后台线程节流写硬件。
        // DDC/CI 一次写入要几十毫秒，原来每来一个 MouseMove 就同步写一次，
        // 等于把界面刷新堵在 I2C 上，手感就是一卡一卡、不跟手。
        int briLiveIdx = -1;
        int briLive = -1;
        int briPendingIdx = -1;
        int briPending = -1;
        Thread briThread;
        readonly object briLock = new object();

        // 主音量：读不到时 volShown 保持 -1（界面显示不可调）
        float volShown = -1f;
        DateTime volStamp = DateTime.MinValue;
        bool dragVol;
        RectangleF rVol;
        RectangleF rVolTrack;
        float volLive = -1f;

        public DevicePage()
        {
            // 音频 + 显示器 DDC 这一套启动时要半秒，先让界面出来，后台再枚举
            Rescan(true);
        }

        public void Rescan(bool async)
        {
            if (scanning) return;
            if (dragBri >= 0) return;      // 正在拖亮度就别重扫，免得把手感打断
            scanning = true;
            if (!async) { DoScan(); scanning = false; return; }
            Thread t = new Thread(delegate()
            {
                try { DoScan(); }
                catch (Exception ex) { Log.I("device scan: " + ex.Message); }
                scanning = false;
                try
                {
                    if (Host != null && Host.IsHandleCreated)
                    Host.BeginInvoke(new MethodInvoker(delegate
                    {
                        briLiveIdx = -1;       // 已经读回真实值，本地预览可以退休了
                        Audio.ResetVolume();   // 默认输出可能变了，音量接口要重取
                        volStamp = DateTime.MinValue;
                        Host.Redraw();
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void DoScan()
        {
            mics = Audio.List(1);
            spks = Audio.List(0);
            // 先取新列表，再在锁里换引用、释放旧句柄：
            // 后台亮度线程可能正拿着旧句柄写 DDC，句柄一被释放就会崩，所以两边必须互斥。
            List<Brightness.Screen> next = Brightness.Scan();
            lock (briLock)
            {
                List<Brightness.Screen> old = screens;
                screens = next;
                if (old != null && old != next) Brightness.Release(old);
            }
            List<string> audioNames = new List<string>();
            for (int i = 0; i < mics.Count; i++) audioNames.Add(mics[i].Name);
            for (int i = 0; i < spks.Count; i++) audioNames.Add(spks[i].Name);
            bt = ReadBluetooth(audioNames);
            lastScan = DateTime.Now;

            int briOk = 0;
            for (int i = 0; i < screens.Count; i++) if (screens[i].Ok) briOk++;
            Log.I("devices: mic=" + mics.Count + " spk=" + spks.Count
                + " screen=" + screens.Count + " briOk=" + briOk + " bt=" + bt.Count);
        }

        /// <summary>超长型号名按字符数截断，避免压到右侧信息。</summary>
        static string Cut(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            if (s.Length <= max) return s;
            return s.Substring(0, max - 1).TrimEnd() + "…";
        }

        /// <summary>
        /// 蓝牙列表以系统配对表（BTHPORT）为准：配对过就在，不依赖当前有没有设备节点，
        /// 所以断开不会被误判成"消失"，新配对刷新一下就出来。
        /// 连接状态看两处：LE 设备的 GATT 服务树只在真连着时存在；音频设备则看它有没有出现在音频端点里。
        /// </summary>
        static List<string[]> ReadBluetooth(List<string> audioNames)
        {
            Dictionary<string, string> nameOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> connected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1) 当前设备节点
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT Name, DeviceID FROM Win32_PnPEntity "
                    + "WHERE PNPClass = 'Bluetooth' OR PNPClass = 'BTHLEDevice' OR PNPClass = 'BTHENUM'"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        string nm = o["Name"] as string;
                        string id = o["DeviceID"] as string;
                        if (string.IsNullOrEmpty(id)) continue;
                        string addr = AddrOf(id);
                        if (addr.Length != 12) continue;

                        // {GUID}_DEV_ 这种 GATT 服务节点，只有链路真的建立时才会枚举出来
                        if (id.StartsWith("BTHLEDEVICE", StringComparison.OrdinalIgnoreCase))
                        {
                            connected.Add(addr);
                            continue;
                        }
                        if (id.IndexOf("RFCOMM", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (id.IndexOf("TDI", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (id.IndexOf("\\Dev_", StringComparison.OrdinalIgnoreCase) <= 0) continue;
                        if (!string.IsNullOrEmpty(nm) && !nameOf.ContainsKey(addr)) nameOf[addr] = nm;
                    }
                }
            }
            catch (Exception ex) { Log.I("bt pnp: " + ex.Message); }

            // 2) 配对表：项名就是 12 位蓝牙地址，Name 是 UTF-8 字节串
            List<string[]> list = new List<string[]>();
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    "SYSTEM\\CurrentControlSet\\Services\\BTHPORT\\Parameters\\Devices"))
                {
                    if (k != null)
                    {
                        string[] subs = k.GetSubKeyNames();
                        for (int i = 0; i < subs.Length; i++)
                        {
                            string addr = subs[i].ToLowerInvariant();
                            if (addr.Length != 12) continue;
                            string nm = null;
                            using (Microsoft.Win32.RegistryKey d = k.OpenSubKey(subs[i]))
                            {
                                if (d != null)
                                {
                                    byte[] raw = d.GetValue("Name") as byte[];
                                    if (raw != null && raw.Length > 0)
                                        nm = System.Text.Encoding.UTF8.GetString(raw).TrimEnd('\0').Trim();
                                }
                            }
                            if (string.IsNullOrEmpty(nm)) nameOf.TryGetValue(addr, out nm);
                            if (string.IsNullOrEmpty(nm)) continue;
                            list.Add(new string[] { nm, StateOf(addr, nm, connected, audioNames) });
                        }
                    }
                }
            }
            catch (Exception ex) { Log.I("bt reg: " + ex.Message); }

            if (list.Count == 0)
            {
                foreach (KeyValuePair<string, string> kv in nameOf)
                    list.Add(new string[] { kv.Value, StateOf(kv.Key, kv.Value, connected, audioNames) });
            }

            // 同名合并：双模键鼠会同时占经典与 LE 两个地址，用户眼里就是一个设备
            Dictionary<string, int> at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<string[]> merged = new List<string[]>();
            for (int i = 0; i < list.Count; i++)
            {
                int pos;
                if (at.TryGetValue(list[i][0], out pos))
                {
                    if (list[i][1] == "已连接") merged[pos][1] = "已连接";
                    continue;
                }
                at[list[i][0]] = merged.Count;
                merged.Add(list[i]);
            }
            list = merged;

            list.Sort(delegate(string[] a, string[] b)
            {
                int ra = a[1] == "已连接" ? 0 : 1;
                int rb = b[1] == "已连接" ? 0 : 1;
                if (ra != rb) return ra - rb;
                return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase);
            });
            if (list.Count > 16) list.RemoveRange(16, list.Count - 16);
            return list;
        }

        static string StateOf(string addr, string name, HashSet<string> connected, List<string> audioNames)
        {
            if (connected.Contains(addr)) return "已连接";
            if (audioNames != null && !string.IsNullOrEmpty(name))
            {
                for (int i = 0; i < audioNames.Count; i++)
                {
                    string an = audioNames[i];
                    if (string.IsNullOrEmpty(an)) continue;
                    if (an.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return "已连接";
                }
            }
            return "已配对";
        }

        /// <summary>从 DeviceID 里抠出 12 位蓝牙地址；GUID 里的 12 位片段前面是 '-'，不会误命中。</summary>
        static string AddrOf(string id)
        {
            for (int i = 1; i + 12 <= id.Length; i++)
            {
                char prev = id[i - 1];
                if (prev != '_' && prev != '\\' && prev != '&') continue;
                bool ok = true;
                for (int k = 0; k < 12; k++)
                {
                    if (!Uri.IsHexDigit(id[i + k])) { ok = false; break; }
                }
                if (!ok) continue;
                if (i + 12 < id.Length && Uri.IsHexDigit(id[i + 12])) continue;
                return id.Substring(i, 12).ToLowerInvariant();
            }
            return "";
        }

        public override void Draw(Graphics g, RectangleF v)
        {
            if ((DateTime.Now - lastScan).TotalSeconds > 8 && !scanning) Rescan(true);

            micHits.Clear(); spkHits.Clear(); briHits.Clear();

            float y = v.Y - Scroll;
            float w = v.Width;
            float pad = Dpi.F(16);

            // ============ 麦克风 ============
            y = Section(g, v, y, "麦克风输入", "选一个设为系统默认输入");
            float hMic = Dpi.F(28) + Math.Max(1, mics.Count) * Dpi.F(46) + Dpi.F(8);
            RectangleF cMic = new RectangleF(v.X, y, w, hMic);
            Skin.CardBox(g, cMic, Dpi.F(16));
            if (mics.Count == 0)
                Skin.TextL(g, scanning ? "正在读取设备…" : "没有检测到麦克风", Skin.F(12f), Skin.Ink3,
                    new RectangleF(cMic.X + pad, cMic.Y + Dpi.F(14), cMic.Width - pad * 2, Dpi.F(24)));
            for (int i = 0; i < mics.Count; i++)
            {
                RectangleF row = new RectangleF(cMic.X + Dpi.F(8), cMic.Y + Dpi.F(8) + i * Dpi.F(46),
                                                cMic.Width - Dpi.F(16), Dpi.F(42));
                DrawDeviceRow(g, row, mics[i], "mic");
                micHits.Add(new KeyValuePair<RectangleF, int>(row, i));
            }
            y = cMic.Bottom + Dpi.F(16);

            // ============ 播放设备 ============
            y = Section(g, v, y, "播放设备", "切换系统默认输出 · 拖动调音量");
            float hVol = Dpi.F(50);
            float hSpk = Dpi.F(28) + hVol + Math.Max(1, spks.Count) * Dpi.F(46) + Dpi.F(8);
            RectangleF cSpk = new RectangleF(v.X, y, w, hSpk);
            Skin.CardBox(g, cSpk, Dpi.F(16));
            if (spks.Count == 0)
                Skin.TextL(g, scanning ? "正在读取设备…" : "没有检测到播放设备", Skin.F(12f), Skin.Ink3,
                    new RectangleF(cSpk.X + pad, cSpk.Y + Dpi.F(14), cSpk.Width - pad * 2, Dpi.F(24)));
            rVol = new RectangleF(cSpk.X + Dpi.F(8), cSpk.Y + Dpi.F(6), cSpk.Width - Dpi.F(16), hVol);
            DrawVolume(g, rVol);
            for (int i = 0; i < spks.Count; i++)
            {
                RectangleF row = new RectangleF(cSpk.X + Dpi.F(8),
                                                cSpk.Y + Dpi.F(6) + hVol + i * Dpi.F(46),
                                                cSpk.Width - Dpi.F(16), Dpi.F(42));
                DrawDeviceRow(g, row, spks[i], "spk");
                spkHits.Add(new KeyValuePair<RectangleF, int>(row, i));
            }
            y = cSpk.Bottom + Dpi.F(16);

            // ============ 显示器亮度 ============
            y = Section(g, v, y, "显示器亮度", "直接调背光，外接屏也行");
            float hBri = Dpi.F(24) + Math.Max(1, screens.Count) * Dpi.F(62) + Dpi.F(6);
            RectangleF cBri = new RectangleF(v.X, y, w, hBri);
            Skin.CardBox(g, cBri, Dpi.F(16));
            if (screens.Count == 0)
                Skin.TextL(g, "没有读到可调亮度的显示器", Skin.F(12f), Skin.Ink3,
                    new RectangleF(cBri.X + pad, cBri.Y + Dpi.F(12), cBri.Width - pad * 2, Dpi.F(24)));
            for (int i = 0; i < screens.Count; i++)
            {
                Brightness.Screen s = screens[i];
                float ry = cBri.Y + Dpi.F(10) + i * Dpi.F(62);
                string label = (s.Name == null ? ("显示器 " + (i + 1)) : s.Name);
                if (s.W > 0 && s.H > 0) label += " · " + s.W + "×" + s.H;
                // dxva2 只会说「Generic PnP Monitor」，换成 EDID 里的真实型号
                string resKey = s.W + "×" + s.H;
                for (int k = 0; k < Probe.HwScreens.Count; k++)
                {
                    if (Probe.HwScreens[k][1] == resKey)
                    {
                        label = Probe.HwScreens[k][0] + " · " + resKey;
                        break;
                    }
                }
                Skin.TextL(g, label, Skin.F(12.5f), Skin.Ink,
                    new RectangleF(cBri.X + pad, ry, cBri.Width - pad * 2 - Dpi.F(56), Dpi.F(18)));
                // 拖动中优先用本地值：DDC 写进去再读回来有延迟，直接用读回值滑块会「追不上手」
                int cur = (briLiveIdx == i && briLive >= 0) ? briLive : s.Cur;
                Skin.TextR(g, s.Ok ? (cur * 100 / Math.Max(1, s.Max)) + " %" : "不可调",
                    Skin.F(11.5f), s.Ok ? Skin.Ink2 : Skin.Ink3,
                    new RectangleF(cBri.Right - pad - Dpi.F(56), ry, Dpi.F(56), Dpi.F(18)));

                RectangleF track = new RectangleF(cBri.X + pad, ry + Dpi.F(28), cBri.Width - pad * 2, Dpi.F(6));
                if (!s.Ok)
                {
                    // 不支持 DDC/CI：不画滑块，给一条虚线提示
                    using (Pen pen = new Pen(Skin.Track, Dpi.F(1.4f)))
                    {
                        pen.DashStyle = DashStyle.Dot;
                        g.DrawLine(pen, track.X, track.Y + track.Height / 2f, track.Right, track.Y + track.Height / 2f);
                    }
                    Skin.TextL(g, "这台显示器没开放 DDC/CI，亮度只能在显示器按钮上调",
                        Skin.F(10f), Skin.Ink3,
                        new RectangleF(cBri.X + pad, track.Bottom + Dpi.F(4), cBri.Width - pad * 2, Dpi.F(16)));
                }
                else
                {
                    float p = (float)cur / Math.Max(1, s.Max);
                    Theme.Fill(g, track, Dpi.F(3), Skin.Track);
                    if (p > 0)
                    {
                        RectangleF fill = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * p), track.Height);
                        Theme.Fill(g, fill, Dpi.F(3), Skin.P1);
                        using (SolidBrush b = new SolidBrush(Skin.Card))
                            g.FillEllipse(b, fill.Right - Dpi.F(7), track.Y - Dpi.F(5), Dpi.F(16), Dpi.F(16));
                        using (Pen pen = new Pen(Skin.P1, Dpi.F(2f)))
                            g.DrawEllipse(pen, fill.Right - Dpi.F(5), track.Y - Dpi.F(3), Dpi.F(12), Dpi.F(12));
                    }
                    briHits.Add(new KeyValuePair<RectangleF, int>(
                        new RectangleF(track.X, track.Y - Dpi.F(10), track.Width, Dpi.F(26)), i));
                }
            }
            y = cBri.Bottom + Dpi.F(16);

            // ============ 本机硬件 ============
            {
                List<string[]> scr = Probe.HwScreens;
                List<string[]> dsk = Probe.HwDisks;
                List<string> gpu = Probe.HwGpus;
                int rows = Math.Max(1, scr.Count) + Math.Max(1, gpu.Count) + 2
                         + Math.Max(1, dsk.Count) + 2;

                y = Section(g, v, y, "本机硬件", "只读 · 自动识别");
                RectangleF cHw = new RectangleF(v.X, y, w, Dpi.F(26) + rows * Dpi.F(30) + Dpi.F(10));
                Skin.CardBox(g, cHw, Dpi.F(16));

                float ry = cHw.Y + Dpi.F(14);
                float lx = cHw.X + pad;
                float kw = Dpi.F(58);
                float tailW = Dpi.F(150);

                Action<string, string, string> row = delegate(string k, string val, string tail)
                {
                    Skin.TextL(g, k, Skin.F(11.5f), Skin.Ink3, new RectangleF(lx, ry, kw, Dpi.F(20)));
                    bool hasTail = !string.IsNullOrEmpty(tail);
                    float vw = cHw.Width - pad * 2 - kw - (hasTail ? tailW + Dpi.F(10) : 0);
                    Skin.TextL(g, Cut(val, 56), Skin.F(12f), Skin.Ink,
                        new RectangleF(lx + kw, ry, vw, Dpi.F(20)));
                    if (hasTail)
                        Skin.TextR(g, Cut(tail, 24), Skin.F(11f), Skin.Ink3,
                            new RectangleF(cHw.Right - pad - tailW, ry, tailW, Dpi.F(20)));
                    ry += Dpi.F(30);
                };

                for (int i = 0; i < scr.Count; i++)
                    row(i == 0 ? "显示器" : "", scr[i][0], scr[i][1] + " · " + scr[i][2]);
                if (scr.Count == 0) row("显示器", "未检测到", "");

                for (int i = 0; i < gpu.Count; i++)
                    row(i == 0 ? "显卡" : "", gpu[i], "");
                if (gpu.Count == 0) row("显卡", "未检测到", "");

                row("处理器", Probe.CpuName.Length > 0 ? Probe.CpuName : "—", "");
                row("内存", Probe.MemDesc.Length > 0 ? Probe.MemDesc : "—", "");

                for (int i = 0; i < dsk.Count; i++)
                    row(i == 0 ? "硬盘" : "", dsk[i][0], dsk[i][1]);
                if (dsk.Count == 0) row("硬盘", "未检测到", "");

                row("键盘", Probe.HwKeyboards.Length > 0 ? Probe.HwKeyboards : "—", "");
                row("鼠标", Probe.HwMice.Length > 0 ? Probe.HwMice : "—", "");

                y = cHw.Bottom + Dpi.F(16);
            }

            // ============ 蓝牙 ============
            y = Section(g, v, y, "蓝牙设备", "只读 · 配对请在系统里操作");
            float hBt = Dpi.F(24) + Math.Max(1, bt.Count) * Dpi.F(32) + Dpi.F(8);
            RectangleF cBt = new RectangleF(v.X, y, w, hBt);
            Skin.CardBox(g, cBt, Dpi.F(16));
            if (bt.Count == 0)
                Skin.TextL(g, "没有已配对的蓝牙设备", Skin.F(12f), Skin.Ink3,
                    new RectangleF(cBt.X + pad, cBt.Y + Dpi.F(12), cBt.Width - pad * 2, Dpi.F(24)));
            for (int i = 0; i < bt.Count; i++)
            {
                float ry = cBt.Y + Dpi.F(12) + i * Dpi.F(32);
                Ico.Draw(g, "bt", new RectangleF(cBt.X + pad, ry + Dpi.F(4), Dpi.F(14), Dpi.F(14)), Skin.Ink2, Dpi.F(1.5f));
                Skin.TextL(g, bt[i][0], Skin.F(12f), Skin.Ink,
                    new RectangleF(cBt.X + pad + Dpi.F(22), ry, cBt.Width - pad * 2 - Dpi.F(90), Dpi.F(22)));
                Skin.TextR(g, bt[i][1], Skin.F(11f),
                    bt[i][1] == "已连接" ? Skin.P1 : Skin.Ink3,
                    new RectangleF(cBt.Right - pad - Dpi.F(66), ry, Dpi.F(66), Dpi.F(22)));
            }
            y = cBt.Bottom + Dpi.F(12);

            // 底部固定条：刷新
            float footH = Dpi.F(40);
            RectangleF foot = new RectangleF(v.X, v.Bottom - footH, v.Width, footH);
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(foot.X, foot.Y - Dpi.F(18), Math.Max(foot.Width, 2), Dpi.F(18)),
                Color.FromArgb(0, Skin.Bg2), Skin.Bg2, 90f))
                g.FillRectangle(b, new RectangleF(foot.X, foot.Y - Dpi.F(18), foot.Width, Dpi.F(18)));
            using (SolidBrush b = new SolidBrush(Skin.Bg2))
                g.FillRectangle(b, foot);

            string tip = scanning ? "正在读取设备…"
                       : "每 8 秒自动刷新 · 上次 " + lastScan.ToString("HH:mm:ss");
            Skin.TextL(g, tip, Skin.F(10.5f), Skin.Ink3,
                new RectangleF(foot.X + Dpi.F(2), foot.Y, foot.Width - Dpi.F(112), foot.Height));

            rRefresh = new RectangleF(foot.Right - Dpi.F(92), foot.Y + Dpi.F(6), Dpi.F(92), Dpi.F(30));
            Theme.Fill(g, rRefresh, Dpi.F(15), Skin.Pill);
            Skin.TextC(g, scanning ? "读取中…" : "刷新设备", Skin.F(11.5f), Skin.Ink, rRefresh);

            // 同 MonitorPage：y 已含 -Scroll，算上限时要加回，避免形成滚动反馈振荡
            ScrollMax = Math.Max(0, (y + Scroll) - (v.Bottom - footH) + Dpi.F(8));
            ClampScroll();
        }

        float Section(Graphics g, RectangleF v, float y, string title, string sub)
        {
            Skin.TextL(g, title, Skin.F(12.5f), Skin.Ink,
                new RectangleF(v.X + Dpi.F(4), y, Dpi.F(200), Dpi.F(18)));
            Font f = Skin.F(10.5f);
            Skin.TextR(g, sub, f, Skin.Ink3,
                new RectangleF(v.Right - Dpi.F(260), y, Dpi.F(256), Dpi.F(18)));
            return y + Dpi.F(24);
        }

        /// <summary>默认输出的主音量。拖的时候先用本地值，松手再读回系统真值。</summary>
        void DrawVolume(Graphics g, RectangleF row)
        {
            // 音量会被键盘/耳机按键改掉，节流读一次就够
            if (!dragVol && (DateTime.Now - volStamp).TotalMilliseconds > 500)
            {
                volStamp = DateTime.Now;
                float got = Audio.GetVolume();
                if (got >= 0f) volShown = got;
            }
            float lv = dragVol && volLive >= 0f ? volLive : volShown;
            bool ok = lv >= 0f;
            if (lv < 0f) lv = 0f;

            Ico.Draw(g, "spk", new RectangleF(row.X + Dpi.F(10), row.Y + Dpi.F(8), Dpi.F(16), Dpi.F(16)),
                ok ? Skin.Ink2 : Skin.Ink3, Dpi.F(1.6f));
            Skin.TextL(g, "主音量", Skin.F(12.5f), Skin.Ink,
                new RectangleF(row.X + Dpi.F(34), row.Y, Dpi.F(120), Dpi.F(30)));
            Skin.TextR(g, ok ? Math.Round(lv * 100) + " %" : "不可调", Skin.F(11.5f),
                ok ? Skin.Ink2 : Skin.Ink3,
                new RectangleF(row.Right - Dpi.F(76), row.Y, Dpi.F(66), Dpi.F(30)));

            RectangleF track = new RectangleF(row.X + Dpi.F(34), row.Y + Dpi.F(32),
                                              row.Width - Dpi.F(34) - Dpi.F(12), Dpi.F(6));
            if (!ok)
            {
                using (Pen pen = new Pen(Skin.Track, Dpi.F(1.4f)))
                {
                    pen.DashStyle = DashStyle.Dot;
                    g.DrawLine(pen, track.X, track.Y + track.Height / 2f, track.Right, track.Y + track.Height / 2f);
                }
                rVolTrack = RectangleF.Empty;
                return;
            }

            Theme.Fill(g, track, Dpi.F(3), Skin.Track);
            if (lv > 0f)
            {
                RectangleF fill = new RectangleF(track.X, track.Y,
                    Math.Max(track.Height, track.Width * lv), track.Height);
                Theme.Fill(g, fill, Dpi.F(3), Skin.P1);
                using (SolidBrush b = new SolidBrush(Skin.Card))
                    g.FillEllipse(b, fill.Right - Dpi.F(7), track.Y - Dpi.F(5), Dpi.F(16), Dpi.F(16));
                using (Pen pen = new Pen(Skin.P1, Dpi.F(2f)))
                    g.DrawEllipse(pen, fill.Right - Dpi.F(5), track.Y - Dpi.F(3), Dpi.F(12), Dpi.F(12));
            }
            // 命中区上下各放宽一点，不必精确压在那 6px 上
            rVolTrack = new RectangleF(track.X, track.Y - Dpi.F(12), track.Width, Dpi.F(30));
        }

        void DragVolumeTo(float x)
        {
            if (rVolTrack.Width <= 0f) return;
            float f = (x - rVolTrack.X) / rVolTrack.Width;
            if (f < 0f) f = 0f;
            if (f > 1f) f = 1f;
            // 值没变就别重复写系统，省得每次鼠标抖动都走一遍 COM
            if (dragVol && Math.Abs(f - volLive) < 0.002f) return;
            volLive = f;
            Audio.SetVolume(f);
            Host.Redraw();
        }

        void DrawDeviceRow(Graphics g, RectangleF row, Audio.Endpoint ep, string icon)
        {
            bool on = ep.IsDefault;
            if (on) Theme.Fill(g, row, Dpi.F(10), Skin.Sel);

            Ico.Draw(g, icon, new RectangleF(row.X + Dpi.F(10), row.Y + Dpi.F(13), Dpi.F(16), Dpi.F(16)),
                on ? Skin.P1 : Skin.Ink2, Dpi.F(1.6f));
            Skin.TextL(g, ep.Name, Skin.F(12.5f), on ? Skin.Ink : Skin.Ink2,
                new RectangleF(row.X + Dpi.F(34), row.Y, row.Width - Dpi.F(90), row.Height));

            if (on)
            {
                RectangleF badge = new RectangleF(row.Right - Dpi.F(62), row.Y + Dpi.F(11), Dpi.F(52), Dpi.F(20));
                Theme.Fill(g, badge, Dpi.F(10), Theme.Alpha(Skin.P1, 30));
                Skin.TextC(g, "默认", Skin.F(10.5f), Skin.P1, badge);
            }
        }

        /// <summary>
        /// 切默认设备。CoreAudio 的 SetDefaultEndpoint 是同步 COM 调用，放在 UI 线程里
        /// 很容易卡住半秒甚至更久 —— 用户看到的现象就是「点了没反应 / 延迟 / 窗口假死」。
        /// 所以整个调用丢到后台线程，UI 先给出「正在切换」的即时反馈。
        /// </summary>
        void SwitchAudio(Audio.Endpoint ep, int flow, string label)
        {
            if (switching)
            {
                toast = "上一台还在切换…";
                toastStamp = DateTime.Now;
                Host.Redraw();
                return;
            }
            switching = true;
            toast = "正在切到「" + Cut(ep.Name, 18) + "」…";
            toastStamp = DateTime.Now;
            Host.Redraw();

            string id = ep.Id;
            Thread t = new Thread(delegate()
            {
                bool ok;
                try { ok = Audio.SetDefault(id, flow); }
                catch (Exception ex) { Log.I("switch audio: " + ex.Message); ok = false; }
                switching = false;
                try
                {
                    if (Host != null && Host.IsHandleCreated)
                    Host.BeginInvoke(new MethodInvoker(delegate()
                    {
                        toast = ok ? ("已切为默认" + label) : ("切换失败 · 系统拒绝换" + label);
                        toastStamp = DateTime.Now;
                        Rescan(true);
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        public override void OnDown(PointF p)
        {
            if (rRefresh.Contains(p)) { Rescan(true); return; }

            if (!rVolTrack.IsEmpty && rVolTrack.Contains(p))
            {
                dragVol = true;
                volLive = -1f;
                DragVolumeTo(p.X);
                Host.Capture = true;
                return;
            }

            foreach (KeyValuePair<RectangleF, int> kv in micHits)
            {
                if (kv.Key.Contains(p))
                {
                    Audio.Endpoint ep = mics[kv.Value];
                    if (!ep.IsDefault) SwitchAudio(ep, 1, "麦克风");
                    return;
                }
            }
            foreach (KeyValuePair<RectangleF, int> kv in spkHits)
            {
                if (kv.Key.Contains(p))
                {
                    Audio.Endpoint ep = spks[kv.Value];
                    if (!ep.IsDefault) SwitchAudio(ep, 0, "播放设备");
                    return;
                }
            }
            foreach (KeyValuePair<RectangleF, int> kv in briHits)
            {
                if (kv.Key.Contains(p))
                {
                    dragBri = kv.Value;
                    Brightness.Screen s = screens[kv.Value];
                    if (s.Ok)
                    {
                        int v = (int)((p.X - kv.Key.X) / kv.Key.Width * s.Max);
                        if (v < 0) v = 0;
                        if (v > s.Max) v = s.Max;
                        briLiveIdx = kv.Value;
                        briLive = v;
                        PushBrightness(kv.Value, v);
                        Host.Redraw();
                    }
                    Host.Capture = true;
                    return;
                }
            }
        }

        public override void OnMove(PointF p)
        {
            if (dragVol) { DragVolumeTo(p.X); return; }
            if (dragBri < 0) return;
            foreach (KeyValuePair<RectangleF, int> kv in briHits)
            {
                if (kv.Value != dragBri) continue;
                Brightness.Screen s = screens[dragBri];
                if (!s.Ok) return;
                float f = (p.X - kv.Key.X) / Math.Max(1, kv.Key.Width);
                if (f < 0) f = 0;
                if (f > 1) f = 1;
                int v = (int)(f * s.Max);
                // 只更新本地值和待写值：这一步是纯内存操作，界面立刻跟手；
                // 真正的 DDC 写入交给后台线程按 40ms 节流，鼠标再快也不会把 UI 堵住。
                if (v != briLive)
                {
                    briLiveIdx = dragBri;
                    briLive = v;
                    PushBrightness(dragBri, v);
                    Host.Redraw();
                }
                return;
            }
        }

        /// <summary>
        /// 把目标亮度交给后台写入线程。连续拖动时只会写下一次拿到的「最新值」，
        /// 中间态自动合并，既跟手又不会把显示器 I2C 打满。
        /// </summary>
        void PushBrightness(int idx, int val)
        {
            briPendingIdx = idx;
            briPending = val;
            if (briThread != null) return;
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    Thread.Sleep(70);   // DDC 单次写入本身要几十毫秒，节流太快反而排队
                    int idx2 = briPendingIdx;
                    if (idx2 < 0) continue;
                    int val2 = briPending;
                    briPendingIdx = -1;
                    lock (briLock)
                    {
                        List<Brightness.Screen> sc = screens;
                        if (sc == null || idx2 >= sc.Count) continue;
                        Brightness.Screen s2 = sc[idx2];
                        if (s2 == null || !s2.Ok) continue;
                        try { Brightness.Set(s2, val2); } catch { }
                    }
                }
            });
            t.IsBackground = true;
            briThread = t;
            t.Start();
        }

        public override void OnUp(PointF p)
        {
            if (dragVol)
            {
                DragVolumeTo(p.X);
                dragVol = false;
                float got = Audio.GetVolume();
                if (got >= 0f) volShown = got;
                volLive = -1f;
                volStamp = DateTime.Now;
                Host.Capture = false;
                Host.Redraw();
                return;
            }
            if (dragBri >= 0)
            {
                int idx = dragBri;
                dragBri = -1;
                Host.Capture = false;
                if (briLive >= 0) PushBrightness(idx, briLive);   // 确保最后一格也落下去
                // 500ms 后读回一次真实值，顺便把本地预览交还给硬件
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 500;
                t.Tick += delegate
                {
                    t.Stop();
                    t.Dispose();
                    Rescan(true);
                };
                t.Start();
            }
        }

        public override void OnWheel(int delta, PointF p)
        {
            Scroll -= delta * 0.4f;
            ClampScroll();
        }
    }
}
