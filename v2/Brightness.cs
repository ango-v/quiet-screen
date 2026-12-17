using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace QuietScreen
{
    /// <summary>外接屏亮度（DDC/CI / VCP 0x10）。</summary>
    static class Brightness
    {
        public sealed class Screen
        {
            public string Name;
            public int W, H;
            public int Min = 0;
            public int Max = 100;
            public int Cur = -1;
            public bool Ok;
            public IntPtr Handle;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int L, T, R, B; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
        }

        [DllImport("user32.dll")]
        static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr rc, MonitorEnumProc cb, IntPtr data);
        delegate bool MonitorEnumProc(IntPtr hmon, IntPtr hdc, ref RECT rc, IntPtr data);

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hmon, out uint count);

        [DllImport("dxva2.dll", EntryPoint = "GetPhysicalMonitorsFromHMONITOR", SetLastError = true)]
        static extern bool GetPhysicalMonitorsFromHMONITORPtr(IntPtr hmon, uint count, IntPtr buffer);

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hmon, byte code,
            out uint type, out uint cur, out uint max);

        [DllImport("dxva2.dll", SetLastError = true)]
        static extern bool SetVCPFeature(IntPtr hmon, byte code, uint value);

        [DllImport("dxva2.dll")]
        static extern bool DestroyPhysicalMonitor(IntPtr hmon);

        const byte VCP_BRIGHTNESS = 0x10;
        static bool failLogged;   // 不支持 DDC/CI 的屏只记一次日志

        public static List<Screen> Scan()
        {
            List<Screen> list = new List<Screen>();
            try
            {
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr hmon, IntPtr hdc, ref RECT rc, IntPtr d)
                {
                    uint n;
                    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, out n) || n == 0) return true;

                    int size = Marshal.SizeOf(typeof(PHYSICAL_MONITOR));
                    IntPtr buf = Marshal.AllocHGlobal(size * (int)n);
                    try
                    {
                        for (int z = 0; z < (int)n; z++)
                            Marshal.WriteInt64(buf, z * size, 0);   // 先清零

                        if (!GetPhysicalMonitorsFromHMONITORPtr(hmon, n, buf)) return true;

                        for (int i = 0; i < (int)n; i++)
                        {
                            PHYSICAL_MONITOR pm = (PHYSICAL_MONITOR)Marshal.PtrToStructure(
                                new IntPtr(buf.ToInt64() + i * size), typeof(PHYSICAL_MONITOR));
                            Screen s = new Screen();
                            s.Handle = pm.hPhysicalMonitor;
                            s.Name = pm.szPhysicalMonitorDescription;
                            s.W = rc.R - rc.L;
                            s.H = rc.B - rc.T;

                            uint type, cur, max;
                            type = 0; cur = 0; max = 0;
                            // 注意：dxva2 给的句柄可能是 0（内部索引），不能用 Zero 判无效
                            bool readOk = GetVCPFeatureAndVCPFeatureReply(s.Handle, VCP_BRIGHTNESS, out type, out cur, out max);
                            if (readOk && max > 0)
                            {
                                s.Cur = (int)cur;
                                s.Max = (int)max;
                                s.Ok = true;
                            }
                            else
                            {
                                // 不支持 DDC/CI 的屏每轮都会读失败，只记第一次，避免日志被刷满
                                if (!failLogged)
                                {
                                    failLogged = true;
                                    Log.I("ddc unavailable: " + pm.szPhysicalMonitorDescription
                                          + " err=" + Marshal.GetLastWin32Error());
                                }
                            }
                            list.Add(s);
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception ex) { Log.I("brightness scan: " + ex.Message); }
            return list;
        }

        public static bool Set(Screen s, int value)
        {
            if (s == null || !s.Ok) return false;
            try
            {
                if (value < 0) value = 0;
                if (value > s.Max) value = s.Max;
                bool ok = SetVCPFeature(s.Handle, VCP_BRIGHTNESS, (uint)value);
                if (ok) s.Cur = value;
                else Log.I("brightness set failed err=" + Marshal.GetLastWin32Error() + " value=" + value);
                return ok;
            }
            catch { return false; }
        }

        public static void Release(List<Screen> list)
        {
            foreach (Screen s in list)
                try { DestroyPhysicalMonitor(s.Handle); } catch { }
        }
    }
}
