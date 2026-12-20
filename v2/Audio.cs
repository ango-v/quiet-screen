using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace QuietScreen
{
    /// <summary>CoreAudio 枚举 + 默认设备切换（IPolicyConfig）。</summary>
    static class Audio
    {
        public sealed class Endpoint
        {
            public string Id;
            public string Name;
            public bool IsDefault;
            public int Flow;      // 0 输出 1 输入
        }

        // ---------- COM ----------
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            int GetDevice(string id, out IMMDevice device);
            int RegisterEndpointNotificationCallback(IntPtr client);
            int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            int GetCount(out int count);
            int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr iface);
            int OpenPropertyStore(int access, out IPropertyStore store);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetState(out int state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            int GetCount(out int count);
            int GetAt(int index, out PROPERTYKEY key);
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            int Commit();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY { public Guid fmtid; public int pid; }

        [StructLayout(LayoutKind.Explicit)]
        struct PROPVARIANT
        {
            [FieldOffset(0)] public short vt;
            [FieldOffset(8)] public IntPtr pointerValue;
        }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            int GetMixFormat(string id, out IntPtr fmt);
            int GetDeviceFormat(string id, bool def, out IntPtr fmt);
            int ResetDeviceFormat(string id);
            int SetDeviceFormat(string id, IntPtr endpoint, IntPtr mix);
            int GetProcessingPeriod(string id, bool def, IntPtr a, IntPtr b);
            int SetProcessingPeriod(string id, IntPtr p);
            int GetShareMode(string id, IntPtr mode);
            int SetShareMode(string id, IntPtr mode);
            int GetPropertyValue(string id, IntPtr key, IntPtr value);
            int SetPropertyValue(string id, IntPtr key, IntPtr value);
            int SetDefaultEndpoint(string id, int role);
            int SetEndpointVisibility(string id, int visible);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        class PolicyConfigClient { }

        static readonly PROPERTYKEY PKEY_FriendlyName =
            new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };

        // ---------- 枚举 ----------
        public static List<Endpoint> List(int flow)
        {
            List<Endpoint> result = new List<Endpoint>();
            IMMDeviceEnumerator en = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                string defId = null;
                try
                {
                    IMMDevice def;
                    if (en.GetDefaultAudioEndpoint(flow, 0, out def) == 0 && def != null)
                    {
                        def.GetId(out defId);
                        Marshal.ReleaseComObject(def);
                    }
                }
                catch { }

                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(flow, 1, out col) != 0 || col == null) return result;
                int n;
                col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0 || dev == null) continue;
                    Endpoint ep = new Endpoint();
                    ep.Flow = flow;
                    dev.GetId(out ep.Id);
                    ep.Name = ReadName(dev);
                    ep.IsDefault = defId != null && ep.Id == defId;
                    if (!string.IsNullOrEmpty(ep.Name)) result.Add(ep);
                    Marshal.ReleaseComObject(dev);
                }
                Marshal.ReleaseComObject(col);
            }
            catch (Exception ex) { Log.I("audio list: " + ex.Message); }
            finally
            {
                if (en != null) try { Marshal.ReleaseComObject(en); } catch { }
            }
            return result;
        }

        static string ReadName(IMMDevice dev)
        {
            try
            {
                IPropertyStore ps;
                if (dev.OpenPropertyStore(0, out ps) != 0 || ps == null) return null;
                PROPERTYKEY key = PKEY_FriendlyName;
                PROPVARIANT pv;
                string result = null;
                if (ps.GetValue(ref key, out pv) == 0 && pv.pointerValue != IntPtr.Zero)
                    result = Marshal.PtrToStringUni(pv.pointerValue);
                Marshal.ReleaseComObject(ps);
                return result;
            }
            catch { }
            return null;
        }

        // ---------- 切换 ----------
        public static bool SetDefault(string deviceId, int flow)
        {
            try
            {
                IPolicyConfig pc = (IPolicyConfig)new PolicyConfigClient();
                int hr = pc.SetDefaultEndpoint(deviceId, 0);
                if (hr != 0) hr = pc.SetDefaultEndpoint(deviceId, 1);
                if (hr != 0) hr = pc.SetDefaultEndpoint(deviceId, 2);
                Marshal.ReleaseComObject(pc);
                Log.I("set default (" + flow + ") hr=" + hr);
                return hr == 0;
            }
            catch (Exception ex)
            {
                Log.I("set default failed: " + ex.Message);
                return false;
            }
        }

        // ---------- 音量（默认输出） ----------
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr cb);
            int UnregisterControlChangeNotify(IntPtr cb);
            int GetChannelCount(out uint count);
            int SetMasterVolumeLevel(float db, ref Guid ctx);
            int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int GetMasterVolumeLevel(out float db);
            int GetMasterVolumeLevelScalar(out float level);
            int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            int GetChannelVolumeLevel(uint ch, out float db);
            int GetChannelVolumeLevelScalar(uint ch, out float level);
            int SetMute(bool mute, ref Guid ctx);
            int GetMute(out bool mute);
            int GetVolumeStepInfo(out uint step, out uint stepCount);
            int VolumeStepUp(ref Guid ctx);
            int VolumeStepDown(ref Guid ctx);
            int QueryHardwareSupport(out uint mask);
            int GetVolumeRange(out float min, out float max, out float inc);
        }

        static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        static IAudioEndpointVolume volIface;

        /// <summary>默认输出设备的音量接口。设备换了之后由 ResetVolume 丢掉重取。</summary>
        static IAudioEndpointVolume Vol()
        {
            if (volIface != null) return volIface;
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (en.GetDefaultAudioEndpoint(0, 0, out dev) != 0 || dev == null) return null;
                Guid iid = IID_IAudioEndpointVolume;
                IntPtr p;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return null;
                volIface = (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
            }
            catch (Exception ex) { Log.I("volume open: " + ex.Message); volIface = null; }
            finally
            {
                if (dev != null) try { Marshal.ReleaseComObject(dev); } catch { }
                if (en != null) try { Marshal.ReleaseComObject(en); } catch { }
            }
            return volIface;
        }

        public static void ResetVolume()
        {
            IAudioEndpointVolume v = volIface;
            volIface = null;
            if (v != null) try { Marshal.ReleaseComObject(v); } catch { }
        }

        /// <summary>0..1，读不到返回 -1。</summary>
        public static float GetVolume()
        {
            try
            {
                IAudioEndpointVolume v = Vol();
                if (v == null) return -1f;
                float lv;
                if (v.GetMasterVolumeLevelScalar(out lv) != 0) { ResetVolume(); return -1f; }
                return lv;
            }
            catch { ResetVolume(); return -1f; }
        }

        public static bool SetVolume(float level)
        {
            try
            {
                IAudioEndpointVolume v = Vol();
                if (v == null) return false;
                if (level < 0f) level = 0f;
                if (level > 1f) level = 1f;
                Guid ctx = Guid.Empty;
                if (v.SetMasterVolumeLevelScalar(level, ref ctx) != 0) { ResetVolume(); return false; }
                return true;
            }
            catch { ResetVolume(); return false; }
        }

        public static bool GetMute()
        {
            try
            {
                IAudioEndpointVolume v = Vol();
                if (v == null) return false;
                bool m;
                return v.GetMute(out m) == 0 && m;
            }
            catch { return false; }
        }

        public static void SetMute(bool on)
        {
            try
            {
                IAudioEndpointVolume v = Vol();
                if (v == null) return;
                Guid ctx = Guid.Empty;
                v.SetMute(on, ref ctx);
            }
            catch { }
        }
    }
}
