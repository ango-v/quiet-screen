using System;
using System.IO;
using System.Text;

namespace QuietScreen
{
    /// <summary>配置持久化（%APPDATA%\QuietScreen\config.ini）。</summary>
    static class AppSettings
    {
        static string FilePath { get { return Path.Combine(Program.DataDir, "config.ini"); } }

        public static void Load(MainForm f)
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                int h = 0, m = 0, s = 0, mode = 0, lockOn = 1, nightOn = 0, afterOn = -1;
                for (int i = 0; i < lines.Length; i++)
                {
                    string ln = lines[i].Trim();
                    int eq = ln.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = ln.Substring(0, eq).Trim();
                    string v = ln.Substring(eq + 1).Trim();
                    int n;
                    int.TryParse(v, out n);
                    if (k == "mode") mode = n;
                    else if (k == "h") h = n;
                    else if (k == "m") m = n;
                    else if (k == "s") s = n;
                    else if (k == "lock") lockOn = n;
                    else if (k == "after") afterOn = n;
                    else if (k == "night") nightOn = n;
                }
                f.mode = mode == 1 ? 1 : 0;
                f.afterMode = afterOn >= 0 ? (afterOn == 1 ? 1 : 0) : (lockOn != 0 ? 0 : 1);
                f.night = nightOn != 0;
                f.SetWheel(0, h);
                f.SetWheel(1, m);
                f.SetWheel(2, s);
            }
            catch (Exception ex) { Log.I("settings load: " + ex.Message); }
        }

        public static void Save(MainForm f)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("mode=" + f.mode);
                sb.AppendLine("h=" + f.WheelValue(0));
                sb.AppendLine("m=" + f.WheelValue(1));
                sb.AppendLine("s=" + f.WheelValue(2));
                sb.AppendLine("after=" + f.afterMode);
                sb.AppendLine("night=" + (f.night ? 1 : 0));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { Log.I("settings save: " + ex.Message); }
        }
    }

    /// <summary>保持系统唤醒（防止下载被睡眠挂起）。</summary>
    static class Power
    {
        static bool awake;      // 有任务在跑：别让系统睡眠
        static bool displayed;  // 防窥中：别让显示器断电（否则远程端也什么都看不到）

        static void Apply()
        {
            try
            {
                uint f = Native.ES_CONTINUOUS;
                if (awake) f |= Native.ES_SYSTEM_REQUIRED;
                if (displayed) f |= Native.ES_DISPLAY_REQUIRED;
                Native.SetThreadExecutionState(f);
                Log.I("power: keepAwake=" + awake + " holdDisplay=" + displayed);
            }
            catch { }
        }

        public static void KeepAwake(bool on)
        {
            if (on == awake) return;
            awake = on;
            Apply();
        }

        /// <summary>
        /// 防窥期间必须保证显示器一直"亮着"（内容是黑的，但输出管线活着）。
        /// 一旦显示器被断电/待机，远程端拿到的也会是黑屏 —— 那就等于什么都看不到了。
        /// 注意：这里不能覆盖 KeepAwake 的状态，否则防窥结束后系统会被允许睡眠，下载就断了。
        /// </summary>
        public static void HoldDisplay(bool on)
        {
            if (on == displayed) return;
            displayed = on;
            Apply();
        }
    }
}
