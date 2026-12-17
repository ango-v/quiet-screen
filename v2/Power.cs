using System;

namespace QuietScreen
{
    /// <summary>保持系统唤醒（防止下载被睡眠挂起）。</summary>
    static class Power
    {
        static bool awake;
        static bool displayed;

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

        public static void HoldDisplay(bool on)
        {
            if (on == displayed) return;
            displayed = on;
            Apply();
        }
    }
}
