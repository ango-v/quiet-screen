using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace QuietScreen
{
    /// <summary>
    /// 进程小图标：按 exe 路径缓存。
    /// SHGetFileInfo 首次调用要几毫秒，上百个进程同步取会把界面卡住，
    /// 所以渲染时只查缓存，没命中就排队，交给后台线程慢慢补，补完通知重画。
    /// </summary>
    static class ProcIcon
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint cb, uint flags);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        const uint SHGFI_ICON = 0x100;
        const uint SHGFI_SMALLICON = 0x1;

        static readonly Dictionary<string, Bitmap> cache =
            new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, bool> tried =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> queue = new Queue<string>();
        static Thread worker;
        static Action onReady;

        public static void Init(Action ready)
        {
            onReady = ready;
        }

        /// <summary>渲染时调用。命中直接返回，未命中排一次队并返回 null。</summary>
        public static Bitmap Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (cache)
            {
                Bitmap bmp;
                if (cache.TryGetValue(path, out bmp)) return bmp;
                if (tried.ContainsKey(path)) return null;
                tried[path] = true;
                if (queue.Count < 500) queue.Enqueue(path);
                if (worker != null) return null;
                worker = new Thread(Run);
                worker.IsBackground = true;
                worker.Start();
                return null;
            }
        }

        static void Run()
        {
            while (true)
            {
                string path;
                lock (cache)
                {
                    if (queue.Count == 0) { worker = null; return; }
                    path = queue.Dequeue();
                }
                Bitmap bmp = Extract(path);
                lock (cache)
                {
                    if (bmp != null) cache[path] = bmp;
                    // 路径数有上限（进程换得太勤时兜一下）。这里只清引用不 Dispose：
                    // 界面线程可能正拿着某张图标在画，Dispose 会当场炸，交给 GC 回收更稳。
                    if (cache.Count > 800) cache.Clear();
                    if (tried.Count > 2000) tried.Clear();
                }
                Action cb = onReady;
                if (cb != null) { try { cb(); } catch { } }
            }
        }

        static Bitmap Extract(string path)
        {
            IntPtr hIcon = IntPtr.Zero;
            try
            {
                SHFILEINFO si = new SHFILEINFO();
                // 取大图标再缩到 16：直接要 SHGFI_SMALLICON 在部分 exe 上会拿到
                // 一张模糊的 16px 位图，缩放过的 32px 反而干净
                IntPtr r = SHGetFileInfo(path, 0, ref si,
                    (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_ICON);
                if (r == IntPtr.Zero || si.hIcon == IntPtr.Zero) return null;
                hIcon = si.hIcon;
                Bitmap raw;
                using (Icon ic = Icon.FromHandle(hIcon))
                    raw = ic.ToBitmap();
                if (raw.Width == 16 && raw.Height == 16) return raw;
                Bitmap small = new Bitmap(16, 16);
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(raw, 0, 0, 16, 16);
                }
                raw.Dispose();
                return small;
            }
            catch { return null; }
            finally
            {
                if (hIcon != IntPtr.Zero) { try { DestroyIcon(hIcon); } catch { } }
            }
        }
    }
}
