using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace DS5Haptics
{
    // ---------------- WASAPI 渲染端 COM 互操作 ----------------

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPERTYKEY
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPVARIANT
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p;
        public IntPtr p2;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long hnsBufferDuration, long hnsPeriodicity,
            IntPtr format, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr ev);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(int numFramesRequested, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(int numFramesWritten, int flags);
    }

    /// <summary>一个音频渲染端点及其混音格式。</summary>
    public sealed class AudioEndpoint
    {
        public string Id;
        public string Name;
        public int Channels;
        public int SampleRate;
        public int Bits;
        public int BlockAlign;
        public bool IsFloat;
    }

    /// <summary>
    /// WASAPI 共享模式渲染：把触觉波形写进 DualSense 虚拟 USB 音频端点的 3/4 声道
    /// （与索尼原生游戏走的是同一条通路：应用 → WASAPI → Usbaudio.sys → USB 等时 OUT → 手柄音圈）。
    /// </summary>
    public static class WasapiRender
    {
        private const int DEVICE_STATE_ACTIVE = 0x1;
        private const int STGM_READ = 0;
        private const int CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        private static readonly PROPERTYKEY PKEY_Device_FriendlyName =
            new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };

        private static string GetFriendlyName(IMMDevice dev)
        {
            IPropertyStore store = null;
            try
            {
                if (dev.OpenPropertyStore(STGM_READ, out store) != 0 || store == null) return "";
                PROPVARIANT pv;
                PROPERTYKEY key = PKEY_Device_FriendlyName;
                if (store.GetValue(ref key, out pv) != 0) return "";
                try
                {
                    if (pv.vt == 31 /*VT_LPWSTR*/ && pv.p != IntPtr.Zero) return Marshal.PtrToStringUni(pv.p);
                    return "";
                }
                finally { PropVariantClear(ref pv); }
            }
            catch { return ""; }
            finally { if (store != null) { try { Marshal.ReleaseComObject(store); } catch { } } }
        }

        private static AudioEndpoint Describe(IMMDevice dev, string name)
        {
            AudioEndpoint ep = new AudioEndpoint();
            dev.GetId(out ep.Id);
            ep.Name = name;
            Guid iid = typeof(IAudioClient).GUID;
            object o;
            if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) == 0 && o != null)
            {
                IAudioClient client = (IAudioClient)o;
                try
                {
                    IntPtr pFmt;
                    if (client.GetMixFormat(out pFmt) == 0 && pFmt != IntPtr.Zero)
                    {
                        try
                        {
                            int tag = Marshal.ReadInt16(pFmt, 0) & 0xFFFF;
                            ep.Channels = Marshal.ReadInt16(pFmt, 2) & 0xFFFF;
                            ep.SampleRate = Marshal.ReadInt32(pFmt, 4);
                            ep.BlockAlign = Marshal.ReadInt16(pFmt, 12) & 0xFFFF;
                            ep.Bits = Marshal.ReadInt16(pFmt, 14) & 0xFFFF;
                            ep.IsFloat = tag == 3;
                            if (tag == 0xFFFE)
                            {
                                int valid = Marshal.ReadInt16(pFmt, 18) & 0xFFFF;
                                if (valid != 0) ep.Bits = valid;
                                int sub = Marshal.ReadInt32(pFmt, 24);
                                ep.IsFloat = sub == 3;
                            }
                            if (ep.Bits == 0 && ep.Channels > 0) ep.Bits = ep.BlockAlign * 8 / ep.Channels;
                        }
                        finally { Marshal.FreeCoTaskMem(pFmt); }
                    }
                }
                finally { try { Marshal.ReleaseComObject(client); } catch { } }
            }
            return ep;
        }

        /// <summary>列出所有活动状态的播放端点。</summary>
        public static List<AudioEndpoint> ListRenderEndpoints()
        {
            List<AudioEndpoint> list = new List<AudioEndpoint>();
            IMMDeviceEnumerator en = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(0 /*eRender*/, DEVICE_STATE_ACTIVE, out col) != 0 || col == null) return list;
                int count;
                col.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0 || dev == null) continue;
                    try { list.Add(Describe(dev, GetFriendlyName(dev))); }
                    finally { try { Marshal.ReleaseComObject(dev); } catch { } }
                }
                try { Marshal.ReleaseComObject(col); } catch { }
            }
            catch { }
            finally { if (en != null) { try { Marshal.ReleaseComObject(en); } catch { } } }
            return list;
        }

        /// <summary>取系统默认播放端点（eConsole/eMultimedia），适配模式从这里抓系统/游戏混音。</summary>
        public static AudioEndpoint GetDefaultRenderEndpoint()
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                int hr = en.GetDefaultAudioEndpoint(0 /*eRender*/, 0 /*eConsole*/, out dev);
                if (hr != 0 || dev == null) { dev = null; hr = en.GetDefaultAudioEndpoint(0, 1 /*eMultimedia*/, out dev); }
                if (hr != 0 || dev == null) return null;
                return Describe(dev, GetFriendlyName(dev));
            }
            catch { return null; }
            finally
            {
                try { if (dev != null) Marshal.ReleaseComObject(dev); } catch { }
                try { if (en != null) Marshal.ReleaseComObject(en); } catch { }
            }
        }

        /// <summary>按名称关键字找 DualSense 虚拟声卡端点。</summary>
        public static AudioEndpoint FindDualSenseEndpoint()
        {
            List<AudioEndpoint> all = ListRenderEndpoints();
            for (int i = 0; i < all.Count; i++)
            {
                string n = all[i].Name ?? "";
                if (n.IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Wireless Controller", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("DS5", StringComparison.OrdinalIgnoreCase) >= 0)
                    return all[i];
            }
            return null;
        }

        /// <summary>
        /// 把两路浮点波形写进指定端点的两个声道并播放完（阻塞直到写完）。
        /// channelA/channelB 是端点混音格式里的 0 基声道下标（触觉：2 和 3；耳机：0 和 1）。
        /// </summary>
        public static string Play(AudioEndpoint ep, float[] left, float[] right, int channelA, int channelB,
            out int framesWritten, out int mixChannels, out int mixRate)
        {
            framesWritten = 0; mixChannels = 0; mixRate = 0;
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            IAudioClient client = null;
            IAudioRenderClient render = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                int hr = en.GetDevice(ep.Id, out dev);
                if (hr != 0 || dev == null) return "找不到音频端点 (0x" + hr.ToString("X8") + ")";

                Guid iidClient = typeof(IAudioClient).GUID;
                object o;
                hr = dev.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out o);
                if (hr != 0 || o == null) return "打开端点失败 (0x" + hr.ToString("X8") + ")";
                client = (IAudioClient)o;

                IntPtr pFmt;
                hr = client.GetMixFormat(out pFmt);
                if (hr != 0 || pFmt == IntPtr.Zero) return "GetMixFormat 失败 (0x" + hr.ToString("X8") + ")";

                int tag, ch, rate, blockAlign, bits;
                bool isFloat;
                try
                {
                    tag = Marshal.ReadInt16(pFmt, 0) & 0xFFFF;
                    ch = Marshal.ReadInt16(pFmt, 2) & 0xFFFF;
                    rate = Marshal.ReadInt32(pFmt, 4);
                    blockAlign = Marshal.ReadInt16(pFmt, 12) & 0xFFFF;
                    bits = Marshal.ReadInt16(pFmt, 14) & 0xFFFF;
                    isFloat = tag == 3;
                    if (tag == 0xFFFE)
                    {
                        int valid = Marshal.ReadInt16(pFmt, 18) & 0xFFFF;
                        if (valid != 0) bits = valid;
                        isFloat = Marshal.ReadInt32(pFmt, 24) == 3;
                    }
                    if (bits == 0) bits = blockAlign * 8 / Math.Max(ch, 1);
                }
                catch
                {
                    Marshal.FreeCoTaskMem(pFmt);
                    return "解析混音格式失败";
                }

                mixChannels = ch; mixRate = rate;
                if (channelA >= ch || channelB >= ch)
                {
                    Marshal.FreeCoTaskMem(pFmt);
                    return "端点只有 " + ch + " 声道，没有声道 " + (channelA + 1) + "/" + (channelB + 1) +
                        "（需要在 Windows 声音设置里把该设备配置为四声道/Quadraphonic）";
                }

                hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, 0, 0, 0, pFmt, IntPtr.Zero);
                if (hr != 0) hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, 0, 2000000, 0, pFmt, IntPtr.Zero);
                Marshal.FreeCoTaskMem(pFmt);
                if (hr != 0) return "Initialize 失败 (0x" + hr.ToString("X8") + ")";

                int bufFrames;
                hr = client.GetBufferSize(out bufFrames);
                if (hr != 0 || bufFrames <= 0) return "GetBufferSize 失败 (0x" + hr.ToString("X8") + ")";

                Guid iidRender = typeof(IAudioRenderClient).GUID;
                hr = client.GetService(ref iidRender, out o);
                if (hr != 0 || o == null) return "GetService(Render) 失败 (0x" + hr.ToString("X8") + ")";
                render = (IAudioRenderClient)o;

                hr = client.Start();
                if (hr != 0) return "Start 失败 (0x" + hr.ToString("X8") + ")";

                int total = Math.Max(left.Length, right.Length);
                byte[] scratch = null;
                long pos = 0;
                while (pos < total)
                {
                    int padding;
                    if (client.GetCurrentPadding(out padding) != 0) break;
                    int avail = bufFrames - padding;
                    if (avail <= 0) { Thread.Sleep(2); continue; }
                    if (avail > total - pos) avail = (int)(total - pos);

                    IntPtr data;
                    hr = render.GetBuffer(avail, out data);
                    if (hr != 0 || data == IntPtr.Zero) break;

                    bool isFloat32 = isFloat && bits == 32;
                    bool isInt16 = !isFloat && bits == 16;
                    bool isInt32 = !isFloat && bits == 24; // 24bit 有效位放在 32bit 容器（左对齐）
                    if (isFloat32 || isInt16 || isInt32)
                    {
                        int bytes = avail * blockAlign;
                        if (scratch == null || scratch.Length < bytes) scratch = new byte[bytes];
                        Array.Clear(scratch, 0, bytes);
                        for (int i = 0; i < avail; i++)
                        {
                            long ti = pos + i;
                            float l = ti < left.Length ? left[ti] : 0f;
                            float r = ti < right.Length ? right[ti] : 0f;
                            int oA = i * blockAlign + channelA * (blockAlign / ch);
                            int oB = i * blockAlign + channelB * (blockAlign / ch);
                            if (isFloat32)
                            {
                                WriteFloat(scratch, oA, l); WriteFloat(scratch, oB, r);
                            }
                            else if (isInt16)
                            {
                                WriteInt16(scratch, oA, l); WriteInt16(scratch, oB, r);
                            }
                            else
                            {
                                WriteInt32(scratch, oA, l); WriteInt32(scratch, oB, r);
                            }
                        }
                        Marshal.Copy(scratch, 0, data, bytes);
                    }
                    render.ReleaseBuffer(avail, 0);
                    pos += avail;
                }

                // 等缓冲区里的尾巴播完再停
                int guard = 0;
                while (guard++ < 200)
                {
                    int padding;
                    if (client.GetCurrentPadding(out padding) != 0) break;
                    if (padding == 0) break;
                    Thread.Sleep(5);
                }
                client.Stop();
                framesWritten = (int)pos;
                return null;
            }
            catch (Exception ex)
            {
                return "播放异常: " + ex.Message;
            }
            finally
            {
                try { if (render != null) Marshal.ReleaseComObject(render); } catch { }
                try { if (client != null) Marshal.ReleaseComObject(client); } catch { }
                try { if (dev != null) Marshal.ReleaseComObject(dev); } catch { }
                try { if (en != null) Marshal.ReleaseComObject(en); } catch { }
            }
        }

        private static void WriteFloat(byte[] buf, int off, float v)
        {
            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
            byte[] b = BitConverter.GetBytes(v);
            buf[off] = b[0]; buf[off + 1] = b[1]; buf[off + 2] = b[2]; buf[off + 3] = b[3];
        }

        private static void WriteInt16(byte[] buf, int off, float v)
        {
            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
            short s = (short)Math.Round(v * 32767f);
            buf[off] = (byte)(s & 0xFF); buf[off + 1] = (byte)((s >> 8) & 0xFF);
        }

        private static void WriteInt32(byte[] buf, int off, float v)
        {
            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
            int s = (int)Math.Round((double)v * 2147483647.0);
            buf[off] = (byte)(s & 0xFF); buf[off + 1] = (byte)((s >> 8) & 0xFF);
            buf[off + 2] = (byte)((s >> 16) & 0xFF); buf[off + 3] = (byte)((s >> 24) & 0xFF);
        }
    }
}