using System;
using System.Runtime.InteropServices;
using System.Text;

namespace QuietScreen
{
    /// <summary>Win32 互操作。全部为可靠、非阻塞的调用（不使用全局输入钩子，避免拖死系统输入队列）。</summary>
    static class Native
    {
        // ---- 定时器精度 ----
        // 系统默认定时器分辨率 15.6ms，UI 定时器写 16ms 实际会抖到 28~31ms（≈36fps），
        // 滚轮拖起来就是「一格一格」。提到 1ms 后逐帧重绘才真的跟手。
        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
        public static extern uint TimeBeginPeriod(uint ms);
        [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
        public static extern uint TimeEndPeriod(uint ms);

        // ---- 电源 / 唤醒 ----
        // 注意：SetThreadExecutionState 在 kernel32 里，不在 user32。
        // 写错 DLL 名不会编译报错，只会在运行时抛 EntryPointNotFoundException（被 catch 吞掉，功能静默失效）。
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint SetThreadExecutionState(uint flags);
        public const uint ES_CONTINUOUS = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED = 0x00000002;

        // ---- 锁屏 ----
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool LockWorkStation();

        // ---- 输入状态轮询（非钩子，绝不会阻塞输入） ----
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
        public const int VK_LBUTTON = 0x01;
        public const int VK_RBUTTON = 0x02;
        public const int VK_MBUTTON = 0x04;

        // ---- 窗口 ----
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HTCAPTION = 2;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>阻塞到下一次桌面合成。动画帧用它对齐屏幕刷新，否则帧率跟刷新率对不上，
        /// 再快的帧也会被合成器丢掉一部分，看上去就是抖。</summary>
        [DllImport("dwmapi.dll")]
        public static extern int DwmFlush();

        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWCP_ROUND = 2;

        // ---- 判断当前会话是否处于锁屏/安全桌面 ----
        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr OpenInputDesktop(int dwFlags, bool fInherit, int dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool CloseDesktop(IntPtr hDesktop);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetUserObjectInformation(IntPtr hObj, int nIndex, StringBuilder pvInfo, int nLength, out int lpnLengthNeeded);

        const int UOI_NAME = 2;
        const int DESKTOP_READOBJECTS = 0x0001;

        /// <summary>输入桌面不是 "Default" 即认为已被锁屏 / 处于安全桌面。</summary>
        public static bool IsSessionLocked()
        {
            IntPtr h = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
            if (h == IntPtr.Zero) return true;
            try
            {
                StringBuilder sb = new StringBuilder(260);
                int need;
                if (GetUserObjectInformation(h, UOI_NAME, sb, 520, out need))
                {
                    string name = sb.ToString();
                    return !string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase);
                }
                return false;
            }
            catch { return false; }
            finally { CloseDesktop(h); }
        }

        /// <summary>把 256 个虚拟键的当前按下状态快照到数组（不占用钩子，绝不会阻塞输入）。</summary>
        public static void SnapshotKeys(bool[] into)
        {
            for (int vk = 1; vk < 255; vk++)
                into[vk] = (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        // ---- 防窥：让窗口从屏幕捕获中消失（Win10 2004+） ----
        // WDA_EXCLUDEFROMCAPTURE 的语义：这块窗口只出现在物理显示器上，
        // 任何截图 / DXGI 桌面复制都拿不到它（相当于"只有站在机器前的人能看到"）。
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

        public const uint WDA_NONE = 0x00000000;
        public const uint WDA_MONITOR = 0x00000001;
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        /// <summary>把窗口设为"仅物理屏可见、不进入任何屏幕捕获"。失败返回 false（老系统）。</summary>
        public static bool ExcludeFromCapture(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try { return SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); }
            catch { return false; }
        }

        // ---- 全局热键（防窥模式下的本地退出键） ----
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const int VK_Q = 0x51;

        /// <summary>读回某个窗口当前的捕获排除设置（自检用）。</summary>
        [DllImport("user32.dll")]
        public static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);

        /// <summary>把自己 GetHicon 出来的图标句柄还回去，不然每设一次图标漏一个。</summary>
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        /// <summary>冻结窗口更新：改几何与改裁剪区之间系统若合成一次，会闪出一帧空画面。锁住，解锁时只呈现最终状态。</summary>
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool LockWindowUpdate(IntPtr hWnd);
        // ---- 分层窗口（自己提交整张带透明度的位图）----
        public const int WS_EX_LAYERED = 0x00080000;
        public const int ULW_ALPHA = 0x00000002;

        [StructLayout(LayoutKind.Sequential)]
        public struct ULPOINT { public int X, Y; public ULPOINT(int x, int y) { X = x; Y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        public struct ULSIZE { public int CX, CY; public ULSIZE(int c, int y) { CX = c; CY = y; } }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObj);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObj);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hWnd, IntPtr hdcDst,
            IntPtr pptDst, ref ULSIZE psize, IntPtr hdcSrc, ref ULPOINT pptSrc,
            int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public int bmiColors;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WRECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out WRECT r);

        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        public static extern void CopyMemory(IntPtr dst, IntPtr src, IntPtr len);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage,
            out IntPtr ppvBits, IntPtr hSection, uint offset);

        // ---- 低级键盘钩子：退出息屏最硬的一条路 ----
        public delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc lpfn, IntPtr hMod, uint threadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string name);

        // ---- 系统级关闭显示器 ----
        // 走 Windows 自己的「显示器空闲关闭」同一条路：只请系统把显示器关掉，
        // 背光真正熄灭；任何键鼠输入立刻点亮。不碰显示器任何硬件通道，也不改亮度。
        public const int WM_SYSCOMMAND = 0x0112;
        public const int SC_MONITORPOWER = 0xF170;
        public const int WM_POWERBROADCAST = 0x0218;
        public const int PBT_POWERSETTINGCHANGE = 0x8013;

        public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, int Flags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        /// <summary>请系统关闭显示器（与显示器空闲超时自动关闭是同一个机制）。</summary>
        public static bool MonitorOff(IntPtr hwnd)
        {
            try { SendMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)2); return true; }
            catch { return false; }
        }

        /// <summary>解析 WM_POWERBROADCAST 里的显示器开关状态：0 = 已关，1 = 亮着，-1 = 不是显示器通知。</summary>
        public static int ReadDisplayState(IntPtr lParam)
        {
            try
            {
                if (lParam == IntPtr.Zero) return -1;
                Guid g = (Guid)Marshal.PtrToStructure(lParam, typeof(Guid));
                if (g != GUID_CONSOLE_DISPLAY_STATE) return -1;
                uint len = (uint)Marshal.ReadInt32(lParam, 16);
                if (len < 1) return -1;
                return Marshal.ReadByte(lParam, 20);
            }
            catch { return -1; }
        }

        // ---- 息屏守护：双击判定 + 合成输入 ----
        [DllImport("user32.dll")]
        public static extern int GetDoubleClickTime();

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extraInfo);

        public const uint MOUSEEVENTF_MOVE = 0x0001;
    }
}
