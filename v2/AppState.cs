using System;
using System.IO;
using System.Text;

namespace QuietScreen
{
    /// <summary>全局状态 + config.ini 持久化（不再依赖窗体）。</summary>
    static class AppState
    {
        /// <summary>界面显示的版本号。改这里的时候，v2\Version.cs 的 AssemblyVersion 必须同步。</summary>
        public const string Version = "2.15.12";
        public static DateTime BootAt;

        public static int Mode = 0;          // 0 熄屏 / 1 关机
        public static int After = 0;         // 0 黑屏遮罩 / 1 熄屏（背光归零） / 2 图屏
        public static bool Night = false;    // 深夜模式
        public static string Skin = "purple"; // purple / orange / green / blue / pink
        public static int H, M, S;           // 定时值（息屏）
        public static int H1, M1, S1;        // 定时值（关机）：两条倒计时各记各的时间，互不覆盖
        public static bool AutoOffOnTransfer = false;
        public static bool AutoStart = false;
        public static bool Guard = true;     // 关掉主界面后仍留一个小进程守着呼出热键
        public static int RefreshMs = 1000;
        public static string BgImage = "";        // 自定义背景图路径
        public static string CustomA = "", CustomB = "";  // 自定义主题色 #RRGGBB
        public static int WinW, WinH;             // 紧凑形态下用户拖出来的窗口尺寸（0 = 用预设）
        public static int BriBase = 60;            // 平时屏幕亮度，息屏前记录下来，退出时照这个还原

        static string FilePath { get { return Path.Combine(Program.DataDir, "config.ini"); } }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                int afterOn = -1;
                int h1 = -1, m1 = -1, s1 = -1;
                for (int i = 0; i < lines.Length; i++)
                {
                    string ln = lines[i].Trim();
                    int eq = ln.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = ln.Substring(0, eq).Trim();
                    string v = ln.Substring(eq + 1).Trim();
                    int n;
                    int.TryParse(v, out n);
                    if (k == "mode") Mode = n == 1 ? 1 : 0;
                    else if (k == "h") H = n;
                    else if (k == "m") M = n;
                    else if (k == "s") S = n;
                    else if (k == "h1") h1 = n;
                    else if (k == "m1") m1 = n;
                    else if (k == "s1") s1 = n;
                    else if (k == "after") afterOn = n;
                    else if (k == "night") Night = n != 0;
                    else if (k == "skin") Skin = v;
                    else if (k == "autooff") AutoOffOnTransfer = n != 0;
                    else if (k == "autostart") AutoStart = n != 0;
                    else if (k == "guard") Guard = n != 0;
                    else if (k == "refresh") RefreshMs = n > 0 ? n : 1000;
                    else if (k == "bg") BgImage = v;
                    else if (k == "custom1") CustomA = v;
                    else if (k == "custom2") CustomB = v;
                    else if (k == "winw") WinW = n;
                    else if (k == "winh") WinH = n;
                    else if (k == "bribase") BriBase = n > 0 ? n : 60;
                }
                After = afterOn >= 0 ? Math.Max(0, Math.Min(2, afterOn)) : 0;
                if (H < 0) H = 0; if (H > 23) H = 23;
                if (M < 0) M = 0; if (M > 59) M = 59;
                if (S < 0) S = 0; if (S > 59) S = 59;
                // 旧配置里没有关机那组时间：沿用息屏的设定，不强行给 0
                H1 = h1 >= 0 ? h1 : H; if (H1 > 23) H1 = 23;
                M1 = m1 >= 0 ? m1 : M; if (M1 > 59) M1 = 59;
                S1 = s1 >= 0 ? s1 : S; if (S1 > 59) S1 = 59;
            }
            catch (Exception ex) { Log.I("settings load: " + ex.Message); }
        }

        public static void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("mode=" + Mode);
                sb.AppendLine("h=" + H);
                sb.AppendLine("m=" + M);
                sb.AppendLine("s=" + S);
                sb.AppendLine("h1=" + H1);
                sb.AppendLine("m1=" + M1);
                sb.AppendLine("s1=" + S1);
                sb.AppendLine("after=" + After);
                sb.AppendLine("night=" + (Night ? 1 : 0));
                sb.AppendLine("skin=" + Skin);
                sb.AppendLine("autooff=" + (AutoOffOnTransfer ? 1 : 0));
                sb.AppendLine("autostart=" + (AutoStart ? 1 : 0));
                sb.AppendLine("guard=" + (Guard ? 1 : 0));
                sb.AppendLine("refresh=" + RefreshMs);
                if (!string.IsNullOrEmpty(BgImage)) sb.AppendLine("bg=" + BgImage);
                if (!string.IsNullOrEmpty(CustomA)) sb.AppendLine("custom1=" + CustomA);
                if (!string.IsNullOrEmpty(CustomB)) sb.AppendLine("custom2=" + CustomB);
                sb.AppendLine("winw=" + WinW);
                sb.AppendLine("winh=" + WinH);
                sb.AppendLine("bribase=" + BriBase);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { Log.I("settings save: " + ex.Message); }
        }
    }
}
