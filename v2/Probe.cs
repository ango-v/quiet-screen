using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>系统实时数据采集（网络 / CPU / 内存 / 进程 / 硬件信息）。</summary>
    static class Probe
    {
        // ---------- 网络 ----------
        public static double DownBps, UpBps;
        public static readonly float[] DownHist = new float[60];
        public static readonly float[] UpHist = new float[60];
        static long netIn0, netOut0;
        static DateTime netT0 = DateTime.MinValue;
        public static string NetName = "";
        public static string NetIp = "";
        public static string NetLink = "";
        public static string NetGw = "";

        // ---------- 公网信息（只有用户点「刷新」才请求一次，平时不联网） ----------
        public static string PubIp = "", PubCity = "", PubIsp = "", PubAsn = "", PubTz = "", PubCc = "", PubKind = "";
        public static bool PubBusy;
        public static string PubErr = "";

        // ---------- 手动测速（点击才跑，不占平时带宽） ----------
        public static int SpeedMbps = -1;   // -1 = 尚未测速
        public static bool SpeedBusy;
        public static bool SpeedTried;      // 跑过一轮（用来区分「没测」和「测了但失败」）
        public static DateTime SpeedAt;     // 上一次测速完成时间
        // 测速过程中每 150 ms 记一个瞬时下行（Mbps），测完保留，用来在卡片上画曲线
        public static readonly List<int> SpeedCurve = new List<int>();
        static int speedGen;   // 采样代数：换一轮测速就作废上一轮的采样线程

        static long ReadIn()
        {
            long total = 0;
            try
            {
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < all.Length; i++)
                {
                    NetworkInterface ni = all[i];
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    try
                    {
                        IPv4InterfaceStatistics st = ni.GetIPv4Statistics();
                        total += st.BytesReceived;
                    }
                    catch { }
                }
            }
            catch { }
            return total;
        }

        static long ReadOut()
        {
            long total = 0;
            try
            {
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < all.Length; i++)
                {
                    NetworkInterface ni = all[i];
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    try
                    {
                        IPv4InterfaceStatistics st = ni.GetIPv4Statistics();
                        total += st.BytesSent;
                    }
                    catch { }
                }
            }
            catch { }
            return total;
        }

        public static void TickNet()
        {
            long inb = ReadIn();
            long outb = ReadOut();
            DateTime now = DateTime.Now;
            if (netT0 != DateTime.MinValue)
            {
                double dt = (now - netT0).TotalSeconds;
                if (dt > 0.05)
                {
                    DownBps = Math.Max(0, (inb - netIn0) / dt);
                    UpBps = Math.Max(0, (outb - netOut0) / dt);
                }
            }
            netIn0 = inb; netOut0 = outb; netT0 = now;

            for (int i = 0; i < DownHist.Length - 1; i++)
            {
                DownHist[i] = DownHist[i + 1];
                UpHist[i] = UpHist[i + 1];
            }
            DownHist[DownHist.Length - 1] = (float)DownBps;
            UpHist[UpHist.Length - 1] = (float)UpBps;
        }

        public static void ReadNetInfo()
        {
            try
            {
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
                string bestName = null, bestIp = "", bestLink = "", bestGw = "";
                int bestScore = -1;
                for (int i = 0; i < all.Length; i++)
                {
                    NetworkInterface ni = all[i];
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    IPInterfaceProperties ip = ni.GetIPProperties();
                    string addr = "";
                    for (int k = 0; k < ip.UnicastAddresses.Count; k++)
                    {
                        if (ip.UnicastAddresses[k].Address.AddressFamily ==
                            System.Net.Sockets.AddressFamily.InterNetwork)
                            addr = ip.UnicastAddresses[k].Address.ToString();
                    }
                    if (addr.Length == 0) continue;
                    if (addr.StartsWith("169.254.")) continue;
                    // 代理/隧道网卡常用 198.18.0.0/15 这个保留网段，速率报 100000 Mbps 是假值，直接跳过
                    if (addr.StartsWith("198.18.") || addr.StartsWith("198.19.")) continue;

                    long speed = 0;
                    try { speed = ni.Speed; } catch { }

                    string gw = "";
                    try
                    {
                        for (int k = 0; k < ip.GatewayAddresses.Count; k++)
                        {
                            if (ip.GatewayAddresses[k].Address.AddressFamily ==
                                System.Net.Sockets.AddressFamily.InterNetwork)
                                gw = ip.GatewayAddresses[k].Address.ToString();
                        }
                    }
                    catch { }

                    // 虚拟网卡降权：名字里带这些词的一律排后面
                    string nm = ni.Name + " " + ni.Description;
                    bool tunnel = nm.IndexOf("tun", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("clash", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("mihomo", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("sing-box", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("tailscale", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("zerotier", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("wireguard", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("Fanqie", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (tunnel) continue;
                    bool virt = nm.IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("TAP", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("vEthernet", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("Loopback", StringComparison.OrdinalIgnoreCase) >= 0
                             || nm.IndexOf("Radmin", StringComparison.OrdinalIgnoreCase) >= 0;

                    int score = (virt ? 0 : 100) + (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 20 : 0);
                    if (speed > 100000000) score += 10;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestName = ni.Name;
                        bestIp = addr;
                        bestLink = speed > 1000000 ? (speed / 1000000) + " Mbps" : "";
                        bestGw = gw;
                    }
                }
                if (bestName != null)
                {
                    NetName = bestName; NetIp = bestIp; NetLink = bestLink; NetGw = bestGw;
                    return;
                }
            }
            catch { }
            NetName = "未连接"; NetIp = ""; NetLink = ""; NetGw = "";
        }

        /// <summary>
        /// 查公网 IP 与归属地。只在用户点「刷新」时请求一次，结果留在静态字段里等界面取。
        /// </summary>
        public static void FetchPublic()
        {
            if (PubBusy) return;
            PubBusy = true;
            PubErr = "";
            Thread t = new Thread(delegate()
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(
                        "http://ip-api.com/json/?lang=zh-CN&fields=status,country,countryCode,regionName,city,isp,as,timezone,query,mobile,proxy,hosting");
                    req.Timeout = 9000;
                    req.ReadWriteTimeout = 9000;
                    req.UserAgent = "QuietScreen/2.0";
                    req.Proxy = null;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string js = sr.ReadToEnd();
                        if (JField(js, "status") == "success")
                        {
                            PubIp = JField(js, "query");
                            string city = JField(js, "city");
                            string region = JField(js, "regionName");
                            string country = JField(js, "country");
                            PubCity = string.IsNullOrEmpty(region) || region == city
                                    ? (city + " " + country).Trim()
                                    : (region + " " + city + " " + country).Trim();
                            PubIsp = JField(js, "isp");
                            PubAsn = JField(js, "as");
                            PubTz = JField(js, "timezone");
                            PubCc = JField(js, "countryCode");
                            if (js.IndexOf("\"mobile\":true") >= 0) PubKind = "移动网络";
                            else if (js.IndexOf("\"proxy\":true") >= 0) PubKind = "经代理";
                            else if (js.IndexOf("\"hosting\":true") >= 0) PubKind = "机房 IP";
                            else PubKind = "宽带直连";
                            Log.I("public ip: " + PubIp + " / " + PubIsp + " / " + PubAsn);
                        }
                        else
                        {
                            PubErr = "查询被拒绝 · 稍后再试";
                        }
                    }
                }
                catch (Exception ex)
                {
                    PubErr = "查询失败 · 检查网络";
                    Log.I("public ip failed: " + ex.Message);
                }
                PubBusy = false;
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>极简 JSON 取值，只够读 ip-api 这种一层扁平对象，不引第三方库。</summary>
        static string JField(string js, string key)
        {
            if (string.IsNullOrEmpty(js)) return "";
            string k = "\"" + key + "\":\"";
            int i = js.IndexOf(k, StringComparison.Ordinal);
            if (i < 0) return "";
            i += k.Length;
            int j = js.IndexOf('"', i);
            if (j < 0) return "";
            return js.Substring(i, j - i);
        }

        /// <summary>手动测速：拉公共测速文件取稳定段平均下行，返回整数 Mbps。</summary>
        public static void StartSpeedTest()
        {
            if (SpeedBusy) return;
            SpeedBusy = true;
            SpeedMbps = -1;
            lock (SpeedCurve) SpeedCurve.Clear();
            Thread t = new Thread(delegate()
            {
                int mbps = -1;
                // 逐个源试，全部跑通才采纳；单源测单流会严重低估，所以每源都开 6 条流。
                string[] sources = new string[]
                {
                    "https://mirrors.tuna.tsinghua.edu.cn/ubuntu-releases/24.04/ubuntu-24.04.5.1-desktop-amd64.iso",
                    "https://mirrors.huaweicloud.com/ubuntu-releases/24.04/ubuntu-24.04.5.1-desktop-amd64.iso",
                    "https://speed.cloudflare.com/__down?bytes=30000000"
                };
                for (int i = 0; i < sources.Length && mbps < 0; i++)
                {
                    mbps = MeasureMbps(new string[] { sources[i] }, 5.0);
                    // 这一源没测出结果，把它的采样丢掉，免得曲线留着一段假数据
                    if (mbps < 0) { lock (SpeedCurve) SpeedCurve.Clear(); }
                }
                // 收尾那几格是连接关闭的空档，不是真实带宽，剪掉免得曲线末端挂一段断崖
                lock (SpeedCurve)
                {
                    int trim = 0;
                    while (SpeedCurve.Count > 3 && SpeedCurve[SpeedCurve.Count - 1] <= 0 && trim < 8)
                    {
                        SpeedCurve.RemoveAt(SpeedCurve.Count - 1);
                        trim++;
                    }
                }
                SpeedMbps = mbps;
                SpeedAt = DateTime.Now;
                SpeedTried = true;
                SpeedBusy = false;
                int cn = 0, cmax = 0;
                lock (SpeedCurve)
                {
                    cn = SpeedCurve.Count;
                    for (int q = 0; q < cn; q++) if (SpeedCurve[q] > cmax) cmax = SpeedCurve[q];
                }
                Log.I("speed test: " + mbps + " Mbps curve n=" + cn + " max=" + cmax);
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>
        /// 单连接测速会严重低估宽带（TCP 单流有上限），所以并发开 3 条流取总吞吐。
        /// </summary>
        static int MeasureMbps(string[] urls, double seconds)
        {
            long total = 0;
            const int conns = 6;
            const long chunk = 24L * 1048576;
            Thread[] ts = new Thread[conns];
            for (int i = 0; i < conns; i++)
            {
                string u = urls[i % urls.Length];
                long start = (i / urls.Length) * chunk;
                ts[i] = new Thread(delegate()
                {
                    // 每读到一块就累加到 total，采样线程才能实时算出瞬时速度
                    OneStream(u, start, chunk, seconds, delegate(long add) { Interlocked.Add(ref total, add); });
                });
                ts[i].IsBackground = true;
                ts[i].Start();
            }
            DateTime t0 = DateTime.UtcNow;

            // 采样线程：每 150 ms 记一次瞬时下行，测速卡上的曲线就是这条
            int gen = ++speedGen;
            Thread mon = new Thread(delegate()
            {
                long last = 0;
                int seen = 0;
                DateTime lt = DateTime.UtcNow;
                while (speedGen == gen)
                {
                    Thread.Sleep(150);
                    long now = System.Threading.Interlocked.Read(ref total);
                    double dt = (DateTime.UtcNow - lt).TotalSeconds;
                    if (dt < 0.05) continue;
                    double inst = (now - last) * 8.0 / dt / 1000000.0;
                    last = now;
                    lt = DateTime.UtcNow;
                    // 第一格是 6 条连接刚建立的突发读数，不代表实际带宽，丢掉
                    seen++;
                    if (seen <= 2) continue;
                    int v = (int)Math.Round(inst);
                    if (v < 0) v = 0;
                    lock (SpeedCurve) { if (SpeedCurve.Count < 80) SpeedCurve.Add(v); }
                }
            });
            mon.IsBackground = true;
            mon.Start();

            for (int i = 0; i < conns; i++)
            {
                int left = (int)(15000 - (DateTime.UtcNow - t0).TotalMilliseconds);
                if (left < 200) left = 200;
                try { ts[i].Join(left); } catch { }
            }
            speedGen++;
            if (total < 600000) return -1;
            double mbps = total * 8.0 / seconds / 1000000.0;
            if (mbps < 0.3) return -1;
            return (int)Math.Round(mbps);
        }

        static long OneStream(string url, long start, long len, double seconds, Action<long> progress)
        {
            long total = 0;
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.UserAgent = "QuietScreen/2.0";
                req.AllowAutoRedirect = true;
                req.Proxy = null;
                req.AddRange(start, start + len - 1);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] buf = new byte[65536];
                    DateTime t0 = DateTime.UtcNow;
                    while (true)
                    {
                        int n;
                        try { n = s.Read(buf, 0, buf.Length); }
                        catch { break; }
                        if (n <= 0) break;
                        total += n;
                        if (progress != null) progress(n);
                        if ((DateTime.UtcNow - t0).TotalSeconds >= seconds) break;
                    }
                }
            }
            catch { }
            return total;
        }

        // ---------- CPU ----------
        public static float CpuPct;
        static ulong cpuIdle, cpuKernel, cpuUser;
        static bool cpuInit;

        [StructLayout(LayoutKind.Sequential)]
        struct FILETIME { public uint Low; public uint High; }
        static ulong ToU64(FILETIME f) { return ((ulong)f.High << 32) | f.Low; }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        public static void TickCpu()
        {
            try
            {
                FILETIME i, k, u;
                if (!GetSystemTimes(out i, out k, out u)) return;
                ulong ni = ToU64(i), nk = ToU64(k), nu = ToU64(u);
                if (cpuInit)
                {
                    ulong di = ni - cpuIdle, dk = nk - cpuKernel, du = nu - cpuUser;
                    ulong total = dk + du;
                    if (total > 0)
                    {
                        float busy = (float)(total - di) / total * 100f;
                        if (busy < 0) busy = 0;
                        if (busy > 100) busy = 100;
                        CpuPct = CpuPct * 0.4f + busy * 0.6f;
                    }
                }
                cpuIdle = ni; cpuKernel = nk; cpuUser = nu; cpuInit = true;
            }
            catch { }
        }

        // ---------- 内存 ----------
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX s);

        public static double MemTotalGB, MemUsedGB;

        public static void TickMem()
        {
            try
            {
                MEMORYSTATUSEX s = new MEMORYSTATUSEX();
                s.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (!GlobalMemoryStatusEx(ref s)) return;
                MemTotalGB = s.ullTotalPhys / 1073741824.0;
                MemUsedGB = (s.ullTotalPhys - s.ullAvailPhys) / 1073741824.0;
            }
            catch { }
        }

        public static float MemPct
        {
            get
            {
                if (MemTotalGB <= 0) return 0;
                return (float)(MemUsedGB / MemTotalGB * 100.0);
            }
        }

        // ---------- 磁盘 ----------
        public static double DiskWriteBps, DiskReadBps;
        static long diskW0, diskR0;
        static DateTime diskT0 = DateTime.MinValue;

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessIoCounters(IntPtr h, out IO_COUNTERS c);

        public static void TickDisk()
        {
            long w = 0, r = 0;
            try
            {
                Process[] ps = Process.GetProcesses();
                for (int i = 0; i < ps.Length; i++)
                {
                    try
                    {
                        IO_COUNTERS c;
                        if (GetProcessIoCounters(ps[i].Handle, out c))
                        {
                            w += (long)c.WriteTransferCount;
                            r += (long)c.ReadTransferCount;
                        }
                    }
                    catch { }
                    finally { try { ps[i].Dispose(); } catch { } }
                }
            }
            catch { }

            DateTime now = DateTime.Now;
            if (diskT0 != DateTime.MinValue)
            {
                double dt = (now - diskT0).TotalSeconds;
                if (dt > 0.05)
                {
                    DiskWriteBps = Math.Max(0, (w - diskW0) / dt);
                    DiskReadBps = Math.Max(0, (r - diskR0) / dt);
                }
            }
            diskW0 = w; diskR0 = r; diskT0 = now;
        }

        // ---------- 进程 ----------
        public class ProcRow
        {
            public int Pid;
            public string Name;
            public float Cpu;
            public double MemMB;
            public double WriteBps;
            public double ReadBps;
            public long w0, r0;
            public double cpuSec;
            public DateTime t0;
            public string Title;
            public string Path;      // 可执行文件路径，进程页取图标用；拿不到就是 null
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr hProcess, uint flags, StringBuilder exeName, ref uint size);

        /// <summary>进程的 exe 全路径。受保护进程会失败，返回 null。</summary>
        public static string ImagePath(IntPtr h)
        {
            if (h == IntPtr.Zero) return null;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                uint n = 1024;
                if (QueryFullProcessImageName(h, 0, sb, ref n) && n > 0) return sb.ToString(0, (int)n);
            }
            catch { }
            return null;
        }

        public static readonly List<ProcRow> Procs = new List<ProcRow>();
        static readonly Dictionary<int, ProcRow> prev = new Dictionary<int, ProcRow>();
        public static readonly int Cores = Environment.ProcessorCount;

        public static void TickProcs()
        {
            List<ProcRow> rows = new List<ProcRow>();
            Process[] ps = Process.GetProcesses();
            DateTime now = DateTime.Now;
            for (int i = 0; i < ps.Length; i++)
            {
                Process p = ps[i];
                try
                {
                    ProcRow row = new ProcRow();
                    row.Pid = p.Id;
                    row.Name = p.ProcessName + ".exe";
                    row.MemMB = p.WorkingSet64 / 1048576.0;

                    IO_COUNTERS c;
                    if (GetProcessIoCounters(p.Handle, out c))
                    {
                        row.w0 = (long)c.WriteTransferCount;
                        row.r0 = (long)c.ReadTransferCount;
                    }
                    row.Path = ImagePath(p.Handle);

                    ProcRow old;
                    bool hasOld = prev.TryGetValue(row.Pid, out old);
                    if (hasOld)
                    {
                        double dt = (now - old.t0).TotalSeconds;
                        if (dt > 0.2)
                        {
                            row.WriteBps = Math.Max(0, (row.w0 - old.w0) / dt);
                            row.ReadBps = Math.Max(0, (row.r0 - old.r0) / dt);
                        }
                    }
                    try { row.cpuSec = p.TotalProcessorTime.TotalSeconds; } catch { }
                    if (hasOld)
                    {
                        double dt2 = (now - old.t0).TotalSeconds;
                        if (dt2 > 0.2)
                        {
                            double pct = (row.cpuSec - old.cpuSec) / dt2 / Cores * 100.0;
                            if (pct < 0) pct = 0;
                            if (pct > 100) pct = 100;
                            row.Cpu = old.Cpu * 0.35f + (float)pct * 0.65f;
                        }
                        else row.Cpu = old.Cpu;
                    }
                    row.t0 = now;
                    rows.Add(row);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            prev.Clear();
            for (int i = 0; i < rows.Count; i++) prev[rows[i].Pid] = rows[i];

            rows.Sort(delegate(ProcRow a, ProcRow b)
            {
                double x = a.WriteBps + a.ReadBps;
                double y = b.WriteBps + b.ReadBps;
                if (y > x) return 1;
                if (y < x) return -1;
                return b.MemMB.CompareTo(a.MemMB);
            });

            lock (Procs)
            {
                Procs.Clear();
                Procs.AddRange(rows);
            }
        }

        public static bool Kill(int pid)
        {
            try
            {
                Process p = Process.GetProcessById(pid);
                if (p.Id == Process.GetCurrentProcess().Id) return false;
                p.Kill();
                return true;
            }
            catch (Exception ex)
            {
                Log.I("kill " + pid + " failed: " + ex.Message);
                return false;
            }
        }

        // ---------- 硬件信息（WMI，后台读一次） ----------
        public static string CpuName = "";
        public static string GpuName = "";
        public static string MemDesc = "";
        public static string BoardName = "";
        public static string DiskDesc = "";
        public static string OSDesc = "";
        public static string ScreenDesc = "";
        public static bool HwReady;

        // ---------- 性能页 ----------
        public static int CpuMHz;                                   // CPU 当前频率（MHz）
        public static readonly List<string> GpuVram = new List<string>();   // 与 HwGpus 对齐的显存描述
        public static readonly List<DiskPerf> Disks = new List<DiskPerf>(); // 每块物理磁盘活动率
        public static readonly List<NicPerf> Nics = new List<NicPerf>();    // 每个网卡收发速率
        public static bool PerfActive;                              // 停在性能页才跑 WMI 采集
        static int perfTurn;

        public class DiskPerf { public string Name; public float Active; public double ReadBps, WriteBps; }
        public class NicPerf { public string Name; public double SendBps, RecvBps; }
        public static readonly List<float> GpuPct = new List<float>();      // 与 HwGpus 对齐的占用率 0~100

        // 设备页「本机硬件」用的明细（后台线程采集完整体替换引用，UI 只读）
        public static List<string[]> HwScreens = new List<string[]>();
        public static List<string[]> HwDisks = new List<string[]>();
        public static List<string> HwGpus = new List<string>();
        public static string HwKeyboards = "";
        public static string HwMice = "";

        public static void ReadHardwareAsync()
        {
            Thread t = new Thread(delegate()
            {
                try
                {
                    CpuName = Wmi1("Win32_Processor", "Name");
                    GpuName = Wmi1("Win32_VideoController", "Name");
                    try { CpuMHz = int.Parse(Wmi1("Win32_Processor", "CurrentClockSpeed")); }
                    catch { try { CpuMHz = int.Parse(Wmi1("Win32_Processor", "MaxClockSpeed")); } catch { } }

                    string cap = "", speed = "", slots = "";
                    try
                    {
                        ManagementObjectSearcher se = new ManagementObjectSearcher(
                            "SELECT Capacity,Speed,SMBIOSMemoryType FROM Win32_PhysicalMemory");
                        int count = 0; ulong total = 0; int sp = 0; int gen = 0;
                        foreach (ManagementObject mo in se.Get())
                        {
                            count++;
                            total += Convert.ToUInt64(mo["Capacity"]);
                            try { sp = Convert.ToInt32(mo["Speed"]); } catch { }
                            try { gen = Convert.ToInt32(mo["SMBIOSMemoryType"]); } catch { }
                            mo.Dispose();
                        }
                        cap = (total / 1073741824.0).ToString("0.#") + " GB";
                        string ddr = "";
                        if (gen == 34) ddr = "DDR5";
                        else if (gen == 26) ddr = "DDR4";
                        else if (gen == 24) ddr = "DDR3";
                        if (ddr.Length > 0 && sp > 0) speed = " " + ddr + "-" + sp;
                        else if (sp > 0) speed = " " + sp + " MT/s";
                        slots = count + " 条";
                        MemDesc = cap + speed + " · " + slots;
                    }
                    catch { }

                    BoardName = Wmi1("Win32_BaseBoard", "Product");

                    try
                    {
                        ManagementObjectSearcher se = new ManagementObjectSearcher(
                            "SELECT Model,MediaType,Size FROM Win32_DiskDrive");
                        int n = 0; string first = ""; ulong size = 0;
                        foreach (ManagementObject mo in se.Get())
                        {
                            n++;
                            if (n == 1) first = Convert.ToString(mo["Model"]);
                            try { size += Convert.ToUInt64(mo["Size"]); } catch { }
                            mo.Dispose();
                        }
                        DiskDesc = n + " 块 · " + (size / 1073741824.0).ToString("0") + " GB";
                        if (first.Length > 0) DiskDesc = first.Trim() + " · " + DiskDesc;
                    }
                    catch { }

                    try
                    {
                        ManagementObjectSearcher se = new ManagementObjectSearcher(
                            "SELECT Caption,BuildNumber FROM Win32_OperatingSystem");
                        foreach (ManagementObject mo in se.Get())
                        {
                            OSDesc = Convert.ToString(mo["Caption"]).Replace("Microsoft ", "")
                                  + " · " + Convert.ToString(mo["BuildNumber"]);
                            mo.Dispose();
                        }
                    }
                    catch { }

                    try
                    {
                        ManagementObjectSearcher se = new ManagementObjectSearcher(
                            "SELECT Name FROM Win32_DesktopMonitor");
                        int n = 0;
                        foreach (ManagementObject mo in se.Get())
                        {
                            n++;
                            mo.Dispose();
                        }
                        if (n > 0) ScreenDesc = n + " 台";
                    }
                    catch { }

                    HwReady = true;
                    ReadHwDetail();
                }
                catch (Exception ex) { Log.I("wmi: " + ex.Message); HwReady = true; }
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>显示器：按 PNPID 到注册表 Enum\DISPLAY 下找 EDID，取出真实型号名。</summary>
        static void ReadScreensDetail(List<string[]> into)
        {
            try
            {
                Screen[] ss = Screen.AllScreens;
                for (int i = 0; i < ss.Length; i++)
                {
                    string name = null;
                    string pnpid = null;
                    try
                    {
                        DISPLAY_DEVICE dd = new DISPLAY_DEVICE();
                        dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                        if (EnumDisplayDevices(ss[i].DeviceName, 0, ref dd, 0))
                        {
                            // DeviceID: MONITOR\LEC2769\{guid}\0002 → 第二段就是 PNPID
                            string[] parts = (dd.DeviceID ?? "").Split('\\');
                            if (parts.Length > 1) pnpid = parts[1].Trim();
                        }
                    }
                    catch { }

                    if (!string.IsNullOrEmpty(pnpid))
                    {
                        try
                        {
                            using (Microsoft.Win32.RegistryKey root =
                                Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                                    "SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\" + pnpid))
                            {
                                if (root != null)
                                {
                                    string[] subs = root.GetSubKeyNames();
                                    for (int k = 0; k < subs.Length && name == null; k++)
                                    {
                                        using (Microsoft.Win32.RegistryKey dp =
                                            root.OpenSubKey(subs[k] + "\\Device Parameters"))
                                        {
                                            if (dp == null) continue;
                                            byte[] e = dp.GetValue("EDID") as byte[];
                                            name = EdidName(e);
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    if (string.IsNullOrEmpty(name)) name = VendorName(pnpid);
                    string res = ss[i].Bounds.Width + "×" + ss[i].Bounds.Height;
                    into.Add(new string[] { name, res, ss[i].Primary ? "主屏" : "副屏" });
                }
            }
            catch (Exception ex) { Log.I("screens: " + ex.Message); }
        }

        /// <summary>EDID 读不到时，用 PNP 厂商码兜底，别只写「未识别」。</summary>
        static string VendorName(string pnpid)
        {
            if (string.IsNullOrEmpty(pnpid) || pnpid.Length < 3) return "显示器";
            string v = pnpid.Substring(0, 3).ToUpperInvariant();
            string brand;
            if (v == "LEC") brand = "LECOO";
            else if (v == "CMN") brand = "奇美 笔记本内屏";
            else if (v == "AUO") brand = "友达 笔记本内屏";
            else if (v == "BOE") brand = "京东方 笔记本内屏";
            else if (v == "DEL") brand = "Dell";
            else if (v == "SAM") brand = "三星";
            else if (v == "GSM") brand = "LG";
            else if (v == "HWP" || v == "HPN") brand = "HP";
            else if (v == "AOC") brand = "AOC";
            else if (v == "ACR") brand = "Acer";
            else if (v == "LEN") brand = "Lenovo";
            else if (v == "GAM") brand = "虚拟显示器";
            else if (v == "PHL") brand = "飞利浦";
            else if (v == "MSI") brand = "微星";
            else if (v == "ASU") brand = "华硕";
            else brand = v;
            return brand + " " + pnpid;
        }

        /// <summary>EDID 的 0xFC 描述符里就是显示器型号名。</summary>
        static string EdidName(byte[] e)
        {
            if (e == null || e.Length < 128) return null;
            for (int i = 0; i < 4; i++)
            {
                int o = 54 + i * 18;
                if (o + 18 > e.Length) break;
                if (e[o] != 0 || e[o + 1] != 0 || e[o + 3] != 0xFC) continue;
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int k = 5; k < 18; k++)
                {
                    if (e[o + k] == 0x0A || e[o + k] == 0x00) break;
                    if (e[o + k] >= 32) sb.Append((char)e[o + k]);
                }
                string s = sb.ToString().Trim();
                if (s.Length > 0) return s;
            }
            return null;
        }

        /// <summary>硬盘：型号用 Win32_DiskDrive（更准），SSD/HDD 介质类型借 MSFT_PhysicalDisk 按容量匹配。</summary>
        static void ReadDisksDetail(List<string[]> into)
        {
            Dictionary<ulong, string> media = new Dictionary<ulong, string>();
            try
            {
                ManagementScope sc = new ManagementScope("\\\\.\\root\\Microsoft\\Windows\\Storage");
                sc.Connect();
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(sc,
                    new ObjectQuery("SELECT MediaType,Size FROM MSFT_PhysicalDisk")))
                {
                    foreach (ManagementObject mo in se.Get())
                    {
                        int mt = 0;
                        ulong size = 0;
                        try { mt = Convert.ToInt32(mo["MediaType"]); } catch { }
                        try { size = Convert.ToUInt64(mo["Size"]); } catch { }
                        mo.Dispose();
                        string kind = mt == 3 ? "HDD" : mt == 4 ? "SSD" : mt == 5 ? "SCM" : "磁盘";
                        if (size > 0) media[size] = kind;
                    }
                }
            }
            catch (Exception ex) { Log.I("disk media: " + ex.Message); }

            try
            {
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                    "SELECT Model,Size,MediaType FROM Win32_DiskDrive"))
                {
                    foreach (ManagementObject mo in se.Get())
                    {
                        string nm = Convert.ToString(mo["Model"]);
                        string mt = Convert.ToString(mo["MediaType"]);
                        ulong size = 0;
                        try { size = Convert.ToUInt64(mo["Size"]); } catch { }
                        mo.Dispose();
                        if (string.IsNullOrEmpty(nm)) continue;
                        nm = nm.Replace("SCSI Disk Device", "")
                               .Replace("SATA Disk Device", "")
                               .Replace("USB Device", "").Trim();

                        string kind = "磁盘";
                        if (media.ContainsKey(size)) kind = media[size];
                        else
                        {
                            // 容量最接近的一档，容忍厂商换算差
                            ulong best = 0, bestDiff = ulong.MaxValue;
                            foreach (KeyValuePair<ulong, string> kv in media)
                            {
                                ulong d = kv.Key > size ? kv.Key - size : size - kv.Key;
                                if (d < bestDiff) { bestDiff = d; best = kv.Key; }
                            }
                            if (bestDiff < 20000000000UL) kind = media[best];
                        }

                        bool ext = mt != null && mt.IndexOf("External", StringComparison.OrdinalIgnoreCase) >= 0;
                        string tail = (size / 1000000000.0).ToString("0") + " GB · " + kind + (ext ? " · 外置" : "");
                        // 同型号多块（比如两个同款硬盘盒）加序号，免得看起来像重复一行
                        int same = 0;
                        for (int i = 0; i < into.Count; i++)
                            if (into[i][0] != null && into[i][0].StartsWith(nm, StringComparison.OrdinalIgnoreCase)) same++;
                        if (same > 0) nm = nm + " #" + (same + 1);
                        into.Add(new string[] { nm, tail, "" });
                    }
                }
            }
            catch (Exception ex) { Log.I("disk detail: " + ex.Message); }
        }

        /// <summary>键鼠：按 PnP 类设备枚举，去重后拼成一句话。</summary>
        static string ReadInputDevices(string pnpClass, int keep)
        {
            List<string> names = new List<string>();
            try
            {
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                    "SELECT Name FROM Win32_PnPEntity WHERE PNPClass = '" + pnpClass + "'"))
                {
                    foreach (ManagementObject mo in se.Get())
                    {
                        string nm = Convert.ToString(mo["Name"]);
                        mo.Dispose();
                        if (string.IsNullOrEmpty(nm)) continue;
                        nm = nm.Trim();
                        if (names.Contains(nm)) continue;
                        names.Add(nm);
                    }
                }
            }
            catch { }
            if (names.Count == 0) return "未检测到";
            if (names.Count == 1) return names[0];
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < names.Count && i < keep; i++)
            {
                if (i > 0) sb.Append(" / ");
                sb.Append(names[i]);
            }
            if (names.Count > keep) sb.Append(" 等 " + names.Count + " 个");
            return sb.ToString();
        }

        static void ReadHwDetail()
        {
            try
            {
                List<string[]> screens = new List<string[]>();
                ReadScreensDetail(screens);
                HwScreens = screens;

                List<string[]> disks = new List<string[]>();
                ReadDisksDetail(disks);
                HwDisks = disks;

                List<string> gpus = new List<string>();
                List<string> vrams = new List<string>();
                try
                {
                    using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                        "SELECT Name,AdapterRAM FROM Win32_VideoController"))
                    {
                        foreach (ManagementObject mo in se.Get())
                        {
                            string nm = Convert.ToString(mo["Name"]);
                            ulong ram = 0;
                            try { ram = Convert.ToUInt64(mo["AdapterRAM"]); } catch { }
                            mo.Dispose();
                            if (string.IsNullOrEmpty(nm)) continue;
                            nm = nm.Trim();
                            // 跳过远程/虚拟显卡（GameViewer、Dummy 之类），只留真实显示适配器
                            if (nm.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (nm.IndexOf("Remote", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (nm.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (nm.IndexOf("Indirect", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (!gpus.Contains(nm))
                            {
                                gpus.Add(nm);
                                // AdapterRAM 是 32 位字段，≥4GB 会封顶失真，改用注册表 QWORD
                                string vr = (ram > 0 && ram < 3900000000UL)
                                    ? (ram / 1073741824.0).ToString("0.#") + " GB"
                                    : GpuVramFromRegistry(nm);
                                vrams.Add(vr);
                            }
                        }
                    }
                }
                catch { }
                HwGpus = gpus;
                GpuVram.Clear();
                GpuVram.AddRange(vrams);

                HwKeyboards = ReadInputDevices("Keyboard", 2);
                HwMice = ReadInputDevices("Mouse", 2);
                Log.I("hw: scr=" + HwScreens.Count + " disk=" + HwDisks.Count + " gpu=" + HwGpus.Count
                      + " kb=" + HwKeyboards + " mouse=" + HwMice);
            }
            catch (Exception ex) { Log.I("hw detail: " + ex.Message); }
        }

        /// <summary>显存超过 4GB 时 AdapterRAM 会失真，改从显卡类注册表读 QWORD 真实值。</summary>
        static string GpuVramFromRegistry(string gpuName)
        {
            try
            {
                const string baseKey = "SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (Microsoft.Win32.RegistryKey root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(baseKey))
                {
                    if (root == null) return "";
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        if (sub.Length != 4 || !char.IsDigit(sub[0])) continue;
                        using (Microsoft.Win32.RegistryKey k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string desc = Convert.ToString(k.GetValue("DriverDesc"));
                            object mem = k.GetValue("HardwareInformation.qwMemorySize");
                            if (desc == null || mem == null) continue;
                            if (desc.IndexOf(gpuName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            ulong bytes;
                            try { bytes = Convert.ToUInt64(mem); } catch { continue; }
                            if (bytes > 0) return (bytes / 1073741824.0).ToString("0") + " GB";
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        static string Wmi1(string cls, string prop)
        {
            try
            {
                ManagementObjectSearcher se = new ManagementObjectSearcher("SELECT " + prop + " FROM " + cls);
                foreach (ManagementObject mo in se.Get())
                {
                    string v = Convert.ToString(mo[prop]);
                    mo.Dispose();
                    if (!string.IsNullOrEmpty(v)) return v.Trim();
                }
            }
            catch { }
            return "";
        }

        public static string SpeedText(double bps)
        {
            if (bps >= 1048576) return (bps / 1048576.0).ToString("0.0") + " MB/s";
            if (bps >= 1024) return (bps / 1024.0).ToString("0.0") + " KB/s";
            return bps.ToString("0") + " B/s";
        }

        public static string SpeedNum(double bps)
        {
            if (bps >= 1048576) return (bps / 1048576.0).ToString("0.0");
            if (bps >= 1024) return (bps / 1024.0).ToString("0");
            return bps.ToString("0");
        }

        public static string SpeedUnit(double bps)
        {
            if (bps >= 1048576) return "MB/s";
            if (bps >= 1024) return "KB/s";
            return "B/s";
        }

        // ---------- 性能页实时采集（WMI，后台线程 1 秒一拍） ----------
        public static void StartPerfLoop()
        {
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    try
                    {
                        if (PerfActive)
                        {
                            TickPerfDisk();
                            TickPerfNic();
                            if ((perfTurn++ & 1) == 0) TickPerfGpu();
                        }
                    }
                    catch { }
                    Thread.Sleep(500);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        static void TickPerfDisk()
        {
            try
            {
                List<DiskPerf> list = new List<DiskPerf>();
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                    "SELECT Name,PercentDiskTime,DiskReadBytesPersec,DiskWriteBytesPersec " +
                    "FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk"))
                {
                    foreach (ManagementObject mo in se.Get())
                    {
                        DiskPerf d = new DiskPerf();
                        d.Name = Convert.ToString(mo["Name"]);
                        try { d.Active = Convert.ToSingle(mo["PercentDiskTime"]); } catch { }
                        try { d.ReadBps = Convert.ToDouble(mo["DiskReadBytesPersec"]); } catch { }
                        try { d.WriteBps = Convert.ToDouble(mo["DiskWriteBytesPersec"]); } catch { }
                        mo.Dispose();
                        if (string.IsNullOrEmpty(d.Name)) continue;
                        if (d.Name.IndexOf("_Total", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (d.Active < 0) d.Active = 0;
                        if (d.Active > 100) d.Active = 100;
                        list.Add(d);
                    }
                }
                lock (Disks) { Disks.Clear(); Disks.AddRange(list); }
            }
            catch { }
        }

        static void TickPerfNic()
        {
            try
            {
                List<NicPerf> list = new List<NicPerf>();
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                    "SELECT Name,BytesSentPersec,BytesReceivedPersec " +
                    "FROM Win32_PerfFormattedData_Tcpip_NetworkInterface"))
                {
                    foreach (ManagementObject mo in se.Get())
                    {
                        NicPerf n = new NicPerf();
                        n.Name = Convert.ToString(mo["Name"]);
                        try { n.SendBps = Convert.ToDouble(mo["BytesSentPersec"]); } catch { }
                        try { n.RecvBps = Convert.ToDouble(mo["BytesReceivedPersec"]); } catch { }
                        mo.Dispose();
                        if (string.IsNullOrEmpty(n.Name)) continue;
                        list.Add(n);
                    }
                }
                lock (Nics) { Nics.Clear(); Nics.AddRange(list); }
            }
            catch { }
        }

        // ---------- 显卡占用率 ----------
        // 性能计数器（GPU Engine）的实例名里只有 LUID，没有显卡名字；
        // 用 DXGI 枚举一次适配器，把 LUID 对回显卡名（跟 HwGpus 里的名字一致）。
        static readonly Dictionary<string, string> gpuLuidName = new Dictionary<string, string>();
        static bool gpuLuidTried;

        [DllImport("dxgi.dll")]
        static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDxgiFactory1
        {
            void _0(); void _1(); void _2(); void _3();
            void _4(); void _5(); void _6(); void _7(); void _8();
            [PreserveSig] int EnumAdapters1(uint index, out IntPtr adapter);
        }

        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDxgiAdapter1
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6();
            [PreserveSig] int GetDesc1(out DxgiAdapterDesc desc);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DxgiAdapterDesc
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId, DeviceId, SubSysId, Revision;
            public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
            public uint LuidLow; public int LuidHigh;
            public uint Flags;
        }

        static void InitGpuLuids()
        {
            if (gpuLuidTried) return;
            gpuLuidTried = true;
            try
            {
                Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
                IntPtr fac;
                if (CreateDXGIFactory1(ref iid, out fac) != 0 || fac == IntPtr.Zero) return;
                try
                {
                    IDxgiFactory1 f = (IDxgiFactory1)Marshal.GetObjectForIUnknown(fac);
                    for (uint i = 0; i < 16; i++)
                    {
                        IntPtr ap;
                        if (f.EnumAdapters1(i, out ap) != 0) break;
                        try
                        {
                            IDxgiAdapter1 a = (IDxgiAdapter1)Marshal.GetObjectForIUnknown(ap);
                            DxgiAdapterDesc d;
                            if (a.GetDesc1(out d) == 0 && !string.IsNullOrEmpty(d.Description))
                                gpuLuidName[d.LuidLow.ToString("X8")] = d.Description;
                        }
                        finally { Marshal.Release(ap); }
                    }
                }
                finally { Marshal.Release(fac); }
            }
            catch { }
        }

        static void TickPerfGpu()
        {
            try
            {
                InitGpuLuids();
                if (gpuLuidName.Count == 0 || HwGpus.Count == 0) return;

                // key = luid|引擎类型（3D / Copy / VideoDecode …），值是该引擎上所有进程的占用合计
                Dictionary<string, float> eng = new Dictionary<string, float>();
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                    "SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine"))
                {
                    foreach (ManagementObject mo in se.Get())
                    {
                        string nm = Convert.ToString(mo["Name"]);
                        float v = 0;
                        try { v = Convert.ToSingle(mo["UtilizationPercentage"]); } catch { }
                        mo.Dispose();
                        if (string.IsNullOrEmpty(nm) || v <= 0) continue;
                        int li = nm.IndexOf("luid_", StringComparison.Ordinal);
                        int ei = nm.IndexOf("engtype_", StringComparison.Ordinal);
                        if (li < 0 || ei < 0 || ei <= li) continue;
                        string[] lp = nm.Substring(li + 5, ei - li - 5).Split('_');
                        if (lp.Length < 2) continue;
                        string luid = lp[1];
                        if (luid.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) luid = luid.Substring(2);
                        luid = luid.ToUpperInvariant();
                        if (luid.Length > 8) luid = luid.Substring(luid.Length - 8);
                        luid = luid.PadLeft(8, '0');
                        string gname;
                        if (!gpuLuidName.TryGetValue(luid, out gname)) continue;
                        string key = luid + "|" + nm.Substring(ei + 8);
                        float old;
                        eng.TryGetValue(key, out old);
                        eng[key] = old + v;
                    }
                }

                // 每块卡取各引擎类型里的最高值（跟任务管理器的算法一致）
                Dictionary<string, float> byLuid = new Dictionary<string, float>();
                foreach (KeyValuePair<string, float> kv in eng)
                {
                    string luid = kv.Key.Substring(0, kv.Key.IndexOf('|'));
                    float v = kv.Value > 100f ? 100f : kv.Value;
                    float prev;
                    if (!byLuid.TryGetValue(luid, out prev) || v > prev) byLuid[luid] = v;
                }

                List<float> res = new List<float>();
                for (int i = 0; i < HwGpus.Count; i++)
                {
                    float v = 0;
                    foreach (KeyValuePair<string, float> kv in byLuid)
                    {
                        string gname;
                        if (!gpuLuidName.TryGetValue(kv.Key, out gname)) continue;
                        bool same = string.Equals(gname, HwGpus[i], StringComparison.OrdinalIgnoreCase)
                                 || gname.IndexOf(HwGpus[i], StringComparison.OrdinalIgnoreCase) >= 0
                                 || HwGpus[i].IndexOf(gname, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (same && kv.Value > v) v = kv.Value;
                    }
                    res.Add(v);
                }
                lock (GpuPct) { GpuPct.Clear(); GpuPct.AddRange(res); }
            }
            catch { }
        }
    }
}
