using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace QuietScreen
{
    static class Program
    {
        public static string DataDir;
        public static bool DryRun;
        public static bool PerfLog;
        static Mutex mutex;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        [STAThread]
        public static void Bm(string tag)
        {
            try
            {
                System.IO.File.AppendAllText(System.IO.Path.GetTempPath() + "qs_boot.txt",
                    tag + " " + (int)(DateTime.Now - AppState.BootAt).TotalMilliseconds + "\r\n");
            }
            catch { }
        }

        static void Main(string[] args)
        {
            AppState.BootAt = DateTime.Now;
            DryRun = Has(args, "--dry-run");
            PerfLog = Has(args, "--perf");

            DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuietScreen");
            try { Directory.CreateDirectory(DataDir); }
            catch { DataDir = Path.GetTempPath(); }

            // 热键守护模式：只占着 Ctrl+Shift+`，等主界面被叫起来，不加载任何界面
            if (Has(args, "--guard")) { Guard.Run(); return; }

            Dpi.Init();
            Theme.Init();
            Skin.Init();

            // 界面全部自绘，不走系统主题：省掉 comctl32 的主题初始化
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                Log.I("ThreadException: " + e.Exception);
                try { Blanker.Stop(); } catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log.I("UnhandledException: " + e.ExceptionObject);
            };

            string iconPath = StrArg(args, "--make-icon=");
            if (iconPath != null)
            {
                IconFactory.WriteIco(iconPath);
                return;
            }

            if (Has(args, "--device-test"))
            {
                DeviceTest();
                return;
            }

            int blankSec = IntArg(args, "--blank=");
            if (blankSec > 0)
            {
                Log.I("selftest: blank " + blankSec + "s");
                if (Has(args, "--no-wda")) Blanker.NoWda = true;
                Blanker.Start(Blanker.StyleBlack);
                Thread.Sleep(blankSec * 1000);
                Blanker.Stop();
                Thread.Sleep(900);
                return;
            }

            int privacySec = IntArg(args, "--off=");
            if (privacySec > 0)
            {
                Log.I("selftest: off " + privacySec + "s");
                Blanker.Start(Blanker.StyleOff);
                Thread.Sleep(privacySec * 1000);
                Blanker.Stop();
                Thread.Sleep(900);
                return;
            }

            // 国旗自检：把所有旗子拼成一张图后退出，用来核对形制
            string flagTest = StrArg(args, "--flag-test=");
            if (flagTest != null)
            {
                Flags.Sheet(flagTest);
                Log.I("selftest: flag sheet -> " + flagTest);
                return;
            }

            // 纯渲染自检：截一张界面图后退出（不依赖鼠标操作）
            int autoSec0 = IntArg(args, "--auto=");
            string shot = StrArg(args, "--shot=");
            // 两条倒计时并存自检：--auto-both=息屏秒数,关机秒数
            int autoBothA = -1, autoBothB = -1;
            string autoBoth = StrArg(args, "--auto-both=");
            if (autoBoth != null)
            {
                int ci = autoBoth.IndexOf(',');
                if (ci <= 0 || !int.TryParse(autoBoth.Substring(0, ci), out autoBothA)
                    || !int.TryParse(autoBoth.Substring(ci + 1), out autoBothB))
                    autoBothA = autoBothB = -1;
            }
            if (shot != null)
            {
                // 截图前先把公网信息拉一次，免得截出来一片「未查询」
                try
                {
                    Probe.ReadNetInfo();
                    Probe.FetchPublic();
                    DateTime st0 = DateTime.Now;
                    while (Probe.PubBusy && (DateTime.Now - st0).TotalSeconds < 1.5)
                        System.Threading.Thread.Sleep(80);
                }
                catch { }
                ShellForm f = new ShellForm();
                f.ShotPath = shot;
                f.ShotMode = IntArg(args, "--shot-mode=");
                f.ShotTheme = IntArg(args, "--shot-night=");
                f.ShotWide = IntArg(args, "--shot-wide=") == 1;
                f.ShotSkin = StrArg(args, "--shot-skin=");
                f.ShotSpeed = IntArg(args, "--shot-speed=");
                f.ShotScroll = IntArg(args, "--shot-scroll=");
                if (f.ShotScroll < 0) f.ShotScroll = 0;
                string sizeArg = StrArg(args, "--shot-size=");
                if (sizeArg != null)
                {
                    int xi = sizeArg.IndexOf('x');
                    int tw, th;
                    if (xi > 0
                        && int.TryParse(sizeArg.Substring(0, xi), out tw)
                        && int.TryParse(sizeArg.Substring(xi + 1), out th)
                        && tw > 0 && th > 0)
                    {
                        f.ShotSizeW = tw;
                        f.ShotSizeH = th;
                    }
                }
                int gpShot = IntArg(args, "--goprocess=");
                if (gpShot > 0)
                {
                    f.SetExpanded(true);
                    f.Go(1);
                    f.GoProcess(gpShot);
                }
                int hmShot = IntArg(args, "--hovermini=");
                if (hmShot > 0)
                {
                    f.SetExpanded(true);
                    f.Go(1);
                    f.SelfTestHover(hmShot - 1);
                }
                // 性能卡片自检：--perfhover=1|2|3 悬停；--perfclick=1|2|3 走一遍真实点击跳转
                int perfHover = IntArg(args, "--perfhover=");
                int perfClick = IntArg(args, "--perfclick=");
                if (perfHover > 0 || perfClick > 0)
                {
                    System.Windows.Forms.Timer hv = new System.Windows.Forms.Timer();
                    hv.Interval = 700;
                    hv.Tick += delegate
                    {
                        hv.Stop();
                        hv.Dispose();
                        if (perfClick > 0) f.SelfTestPerfClick(perfClick);
                        else f.SelfTestPerfHover(perfHover);
                    };
                    hv.Start();
                }
                if (autoBothA > 0 && autoBothB > 0)
                {
                    System.Windows.Forms.Timer ab = new System.Windows.Forms.Timer();
                    ab.Interval = 400;
                    ab.Tick += delegate
                    {
                        ab.Stop();
                        ab.Dispose();
                        f.SelfTestCountdownBoth(autoBothA, autoBothB);
                    };
                    ab.Start();
                }
                else if (autoSec0 > 0)
                {
                    System.Windows.Forms.Timer a = new System.Windows.Forms.Timer();
                    a.Interval = 400;
                    a.Tick += delegate
                    {
                        a.Stop();
                        a.Dispose();
                        f.SelfTestCountdown(autoSec0);
                    };
                    a.Start();
                }
                Application.Run(f);
                return;
            }

            // 联网自检：真跑一次公网信息查询 + 一次测速，结果写日志后退出（排障用）
            if (Has(args, "--net-test"))
            {
                Probe.ReadNetInfo();
                Log.I("net-test: name=" + Probe.NetName + " ip=" + Probe.NetIp
                    + " gw=" + Probe.NetGw + " link=" + Probe.NetLink);
                Probe.FetchPublic();
                DateTime t0 = DateTime.Now;
                while (Probe.PubBusy && (DateTime.Now - t0).TotalSeconds < 15)
                    System.Threading.Thread.Sleep(120);
                Log.I("net-test public: ip=" + Probe.PubIp + " city=" + Probe.PubCity
                    + " isp=" + Probe.PubIsp + " asn=" + Probe.PubAsn + " tz=" + Probe.PubTz
                    + " err=" + Probe.PubErr);
                Probe.StartSpeedTest();
                t0 = DateTime.Now;
                while (Probe.SpeedBusy && (DateTime.Now - t0).TotalSeconds < 40)
                    System.Threading.Thread.Sleep(150);
                Log.I("net-test speed: " + Probe.SpeedMbps + " Mbps");
                return;
            }

            // 自检：扫选复制的整条链路（按下 → 拖 → 抬起 → 取文本 → 存图）
            string selTest = StrArg(args, "--sel-test=");
            if (selTest != null)
            {
                ShellForm f = new ShellForm();
                f.Show();
                f.SetExpanded(true);
                f.Go(1);
                System.Windows.Forms.Timer st = new System.Windows.Forms.Timer();
                st.Interval = 1600;
                st.Tick += delegate
                {
                    st.Stop();
                    st.Dispose();
                    try { f.SelfTestSel(selTest); } catch (Exception ex) { Log.I("sel-test: " + ex.Message); }
                    Application.Exit();
                };
                st.Start();
                Application.Run(f);
                return;
            }

            // 自检：直接从监控页三小卡跳进进程页（0 全部 / 1 CPU / 2 内存 / 3 磁盘）
            int gp = IntArg(args, "--goprocess=");
            if (gp > 0 && shot == null)
            {
                ShellForm f = new ShellForm();
                f.Show();
                f.SetExpanded(true);
                f.Go(1);
                f.GoProcess(gp);
                Application.Run(f);
                return;
            }

            // 直接停在某一页（配合 --perf 测各页开销）
            int pageArg = IntArg(args, "--page=");
            int autoSec = IntArg(args, "--auto=");
            if (pageArg > 0 && autoSec <= 0)
            {
                ShellForm f = new ShellForm();
                f.Show();
                f.SetExpanded(true);
                f.Go(pageArg);
                try { Native.TimeBeginPeriod(1); } catch { }
                Application.Run(f);
                try { Native.TimeEndPeriod(1); } catch { }
                return;
            }

            // 拖动压测：持续给滚轮一个速度，复现「拖数字」时的逐帧重绘（配合 --perf 看帧耗时）
            if (Has(args, "--spin"))
            {
                ShellForm f = new ShellForm();
                f.SpinMode = true;
                f.Show();
                try { Native.TimeBeginPeriod(1); } catch { }
                Application.Run(f);
                try { Native.TimeEndPeriod(1); } catch { }
                return;
            }

            // 倒计时自检：走真实"开始倒计时"路径（配合 --dry-run 不真的黑屏/关机）。
            // 带上 --page=N 会在倒计时开始后切走，用来验证「离开定时页到点仍然执行」。
            if (autoSec > 0 || (autoBothA > 0 && autoBothB > 0))
            {
                ShellForm f = new ShellForm();
                f.Show();
                System.Windows.Forms.Timer auto = new System.Windows.Forms.Timer();
                auto.Interval = 800;
                auto.Tick += delegate
                {
                    auto.Stop();
                    auto.Dispose();
                    if (autoBothA > 0 && autoBothB > 0) f.SelfTestCountdownBoth(autoBothA, autoBothB);
                    else f.SelfTestCountdown(autoSec);
                    if (pageArg > 0)
                    {
                        System.Windows.Forms.Timer go = new System.Windows.Forms.Timer();
                        go.Interval = 1200;
                        go.Tick += delegate
                        {
                            go.Stop();
                            go.Dispose();
                            f.SetExpanded(true);
                            f.Go(pageArg);
                        };
                        go.Start();
                    }
                };
                auto.Start();
                Application.Run(f);
                return;
            }

            bool created;
            mutex = new Mutex(true, "QuietScreen.SingleInstance.v1", out created);
            if (!created)
            {
                // 已有实例：把它叫回前台就退出，不弹窗打断用户
                IntPtr hw = FindWindow(null, "静屏");
                if (hw != IntPtr.Zero)
                {
                    ShowWindow(hw, 9);          // SW_RESTORE
                    SetForegroundWindow(hw);
                }
                return;
            }

            try { Native.TimeBeginPeriod(1); } catch { }
            AppState.Load();   // 先读配置，才知道用户要不要"关掉后仍可呼出"
            Blanker.RecoverDim();   // 上次熄屏时进程被强杀过，就把背光还回去
            if (AppState.Guard) Guard.Ensure();   // 保证"没开也能按热键叫起来"
            else Guard.Shutdown();
            ShellForm main = new ShellForm();
            if (IntArg(args, "--selftest=") > 0) main.SelfTest = true;
            Application.Run(main);
            try { Native.TimeEndPeriod(1); } catch { }
            Power.KeepAwake(false);
        }

        static bool Has(string[] args, string key)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>设备链路自检：枚举 → 切换默认麦克风 → 切回；读亮度 → 下调 → 复原。</summary>
        static void DeviceTest()
        {
            System.Collections.Generic.List<Audio.Endpoint> mics = Audio.List(1);
            Log.I("devtest mics=" + mics.Count);
            string orig = null;
            for (int i = 0; i < mics.Count; i++)
            {
                Log.I("  mic[" + i + "] def=" + mics[i].IsDefault + " " + mics[i].Name);
                if (mics[i].IsDefault) orig = mics[i].Id;
            }

            string target = null;
            for (int i = 0; i < mics.Count; i++) if (!mics[i].IsDefault) { target = mics[i].Id; break; }
            if (target != null)
            {
                bool ok = Audio.SetDefault(target, 1);
                Log.I("devtest switch=" + ok);
                Thread.Sleep(700);
                System.Collections.Generic.List<Audio.Endpoint> a1 = Audio.List(1);
                for (int i = 0; i < a1.Count; i++) if (a1[i].IsDefault) Log.I("devtest now=" + a1[i].Name);
                if (orig != null)
                {
                    Audio.SetDefault(orig, 1);
                    Thread.Sleep(700);
                    System.Collections.Generic.List<Audio.Endpoint> a2 = Audio.List(1);
                    for (int i = 0; i < a2.Count; i++) if (a2[i].IsDefault) Log.I("devtest restored=" + a2[i].Name);
                }
            }

            System.Collections.Generic.List<Brightness.Screen> scr = Brightness.Scan();
            for (int i = 0; i < scr.Count; i++)
            {
                Log.I("devtest screen[" + i + "] " + scr[i].Name + " ok=" + scr[i].Ok
                      + " cur=" + scr[i].Cur + " max=" + scr[i].Max
                      + " handle=" + scr[i].Handle.ToInt64());
                if (scr[i].Ok && scr[i].Cur >= 0)
                {
                    int old = scr[i].Cur;
                    int t = old - 8; if (t < 0) t = 0;
                    bool ok = Brightness.Set(scr[i], t);
                    Log.I("devtest bri=" + t + " ok=" + ok);
                    Thread.Sleep(400);
                    Brightness.Set(scr[i], old);
                    Log.I("devtest bri restored=" + old);
                }
            }
            Brightness.Release(scr);
        }

        static int IntArg(string[] args, string prefix)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    int v;
                    if (int.TryParse(args[i].Substring(prefix.Length), out v)) return v;
                }
            }
            return -1;
        }

        static string StrArg(string[] args, string prefix)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length);
            }
            return null;
        }
    }
}
