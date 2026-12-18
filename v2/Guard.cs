using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace QuietScreen
{
    /// <summary>
    /// 热键守护：主界面没开的时候也占着 Ctrl+Shift+`，按下就把主程序拉起来。
    /// 没有窗口、没有托盘、没有界面，只有一条消息循环在等热键。
    /// </summary>
    static class Guard
    {
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
        [DllImport("user32.dll")]
        static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")]
        static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr ShellExecute(IntPtr hwnd, string op, string file, string param, string dir, int show);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string cls, string title);
        [DllImport("psapi.dll")]
        static extern bool EmptyWorkingSet(IntPtr h);
        [DllImport("user32.dll")]
        static extern IntPtr SetTimer(IntPtr hWnd, IntPtr id, uint elapse, IntPtr proc);

        [StructLayout(LayoutKind.Sequential)]
        struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam, lParam;
            public uint time;
            public int x, y;
        }

        const int WM_HOTKEY = 0x0312;
        const int ID = 0x5203;
        const uint MOD_CTRL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000, VK_OEM_3 = 0xC0;
        const string MUTEX = "QuietScreen.HotkeyGuard.v1";
        const string RUNKEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RUNNAME = "QuietScreenGuard";

        public static string ExePath
        {
            get
            {
                try { return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; }
                catch { return System.Windows.Forms.Application.ExecutablePath; }
            }
        }

        static string PidFile
        {
            get { return Path.Combine(Program.DataDir ?? Path.GetTempPath(), "guard.pid"); }
        }

        static Mutex guardMutex;   // 必须留住引用：局部变量会被 GC 回收，互斥量随之失效

        /// <summary>守护进程本体：占热键 → 按下就启动主程序（主程序若已在跑会自己冒出来）。</summary>
        public static void Run()
        {
            bool created;
            guardMutex = new Mutex(true, MUTEX, out created);
            if (!created) return;

            try { File.WriteAllText(PidFile, System.Diagnostics.Process.GetCurrentProcess().Id.ToString()); }
            catch { }

            // 主界面开着的时候它自己也占着这个键，先等着；它一关我们就接管
            bool ok = RegisterHotKey(IntPtr.Zero, ID, MOD_CTRL | MOD_SHIFT | MOD_NOREPEAT, VK_OEM_3);
            while (!ok)
            {
                Thread.Sleep(700);
                ok = RegisterHotKey(IntPtr.Zero, ID, MOD_CTRL | MOD_SHIFT | MOD_NOREPEAT, VK_OEM_3);
            }
            Log.I("guard: hotkey ready");
            // 每分钟把工作集还给系统：任务管理器里这个进程只占一两 MB
            SetTimer(IntPtr.Zero, IntPtr.Zero, 60000, IntPtr.Zero);
            try { EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); } catch { }

            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WM_HOTKEY && msg.wParam.ToInt32() == ID)
                {
                    // 主界面开着的时候它自己的钩子会处理，这里不要再拉一个实例出来
                    if (FindWindow(null, "静屏") == IntPtr.Zero)
                    {
                        try
                        {
                            string exe = ExePath;
                            ShellExecute(IntPtr.Zero, "open", exe, null, Path.GetDirectoryName(exe), 1);
                        }
                        catch { }
                    }
                }
                else if (msg.message == 0x0113)   // WM_TIMER：只在等消息时才来，顺手瘦身
                {
                    try { EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); } catch { }
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            try { UnregisterHotKey(IntPtr.Zero, ID); } catch { }
        }

        /// <summary>主程序启动时调：写开机自启 + 确保守护在跑（已有就什么都不做）。</summary>
        public static void Ensure()
        {
            if (!AppState.Guard) return;
            try
            {
                string exe = ExePath;
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RUNKEY))
                    k.SetValue(RUNNAME, "\"" + exe + "\" --guard");
            }
            catch { }

            bool created;
            using (Mutex probe = new Mutex(true, MUTEX, out created)) { }
            if (!created) return;   // 守护已经在跑了

            try
            {
                string exe = ExePath;
                ShellExecute(IntPtr.Zero, "open", exe, "--guard", Path.GetDirectoryName(exe), 0);
            }
            catch { }
        }

        /// <summary>关掉"后台待命"时用：删开机自启并结束守护。</summary>
        public static void Shutdown()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RUNKEY, true))
                    if (k != null) k.DeleteValue(RUNNAME, false);
            }
            catch { }
            try
            {
                if (File.Exists(PidFile))
                {
                    int pid;
                    if (int.TryParse(File.ReadAllText(PidFile).Trim(), out pid) && pid > 0)
                    {
                        try { System.Diagnostics.Process.GetProcessById(pid).Kill(); } catch { }
                    }
                }
            }
            catch { }
            try { File.Delete(PidFile); } catch { }
        }
    }
}
