using System;
using System.IO;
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

        [STAThread]
        static void Main(string[] args)
        {
            DryRun = Has(args, "--dry-run");
            PerfLog = Has(args, "--perf");

            DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuietScreen");
            try { Directory.CreateDirectory(DataDir); }
            catch { DataDir = Path.GetTempPath(); }

            Dpi.Init();
            Theme.Init();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e)
            {
                Log.I("ThreadException: " + e.Exception);
                // 出任何异常都确保屏幕不会停在黑色
                try { Blanker.Stop(); } catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                Log.I("UnhandledException: " + e.ExceptionObject);
            };

            // ---- 生成程序图标：--make-icon=路径 ----
            string iconPath = StrArg(args, "--make-icon=");
            if (iconPath != null)
            {
                IconFactory.WriteIco(iconPath);
                return;
            }

            // ---- 自检模式：--blank=秒 只黑屏 N 秒，用于验证遮罩与恢复 ----
            int blankSec = IntArg(args, "--blank=");
            if (blankSec > 0)
            {
                Log.I("selftest: blank " + blankSec + "s");
                Blanker.Start(false);
                Thread.Sleep(blankSec * 1000);
                Blanker.Stop();
                Thread.Sleep(700);
                Log.I("selftest: done, blanker active=" + Blanker.Active);
                return;
            }

            // ---- 自检模式：--privacy=秒 直接进防窥 N 秒 ----
            // 用于验证"本机全黑、但捕获/远程仍能看到真实桌面"。
            int privacySec = IntArg(args, "--privacy=");
            if (privacySec > 0)
            {
                Log.I("selftest: privacy " + privacySec + "s (monitor kept on)");
                Power.HoldDisplay(true);
                Blanker.Start(false, true);
                Thread.Sleep(privacySec * 1000);
                Blanker.Stop();
                Thread.Sleep(700);
                Power.HoldDisplay(false);
                Log.I("selftest: privacy done, active=" + Blanker.Active);
                return;
            }

            bool created;
            mutex = new Mutex(true, "QuietScreen.SingleInstance.v1", out created);
            if (!created)
            {
                MessageBox.Show("静屏已经在运行了。", "静屏", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.Run(new MainForm());
            Power.KeepAwake(false);
        }

        static bool Has(string[] args, string key)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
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
            return 0;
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
