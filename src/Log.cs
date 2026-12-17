using System;
using System.IO;
using System.Text;

namespace QuietScreen
{
    /// <summary>极简日志（便于事后排查"黑屏为什么没恢复"这类问题）。</summary>
    static class Log
    {
        static readonly object gate = new object();
        public static string FilePath = Path.Combine(Program.DataDir, "log.txt");

        public static void I(string msg)
        {
            try
            {
                lock (gate)
                {
                    FileInfo fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 256 * 1024)
                    {
                        try { File.Delete(FilePath); } catch { }
                    }
                    File.AppendAllText(FilePath,
                        DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
