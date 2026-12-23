using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace DS5Haptics
{
    /// <summary>发现的 DualSense HID 设备信息。</summary>
    public sealed class DsDevice
    {
        public string Path;
        public ushort VendorId;
        public ushort ProductId;
        public bool IsBluetooth;
        public bool IsVirtual;
        public bool IsEdge;
        public int InputReportLen;
        public int OutputReportLen;
        public int FeatureReportLen;
    }

    /// <summary>DualSense HID 枚举与输入报告（加速度计）解析。</summary>
    public static class DualSense
    {
        public const ushort VID_SONY = 0x054C;
        public const ushort PID_DUALSENSE = 0x0CE6;
        public const ushort PID_DUALSENSE_EDGE = 0x0DF2;

        /// <summary>枚举当前对普通程序可见的 DualSense（物理蓝牙手柄会被 vDS/HidHide 隐藏，只剩虚拟 USB 手柄可见）。</summary>
        public static List<DsDevice> Enumerate()
        {
            List<DsDevice> result = new List<DsDevice>();
            Guid hidGuid;
            Native.HidD_GetHidGuid(out hidGuid);

            IntPtr set = Native.SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero,
                Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;

            try
            {
                for (int index = 0; ; index++)
                {
                    Native.SP_DEVICE_INTERFACE_DATA iface = new Native.SP_DEVICE_INTERFACE_DATA();
                    iface.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVICE_INTERFACE_DATA));
                    if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref iface)) break;

                    int needed = 0;
                    Native.SetupDiGetDeviceInterfaceDetailW(set, ref iface, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                    if (needed <= 0) continue;

                    // 用原始内存缓冲区接收变长结构，避免结构体封送布局差异
                    IntPtr buf = Marshal.AllocHGlobal(needed);
                    string path = null;
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        int req2 = 0;
                        if (Native.SetupDiGetDeviceInterfaceDetailW(set, ref iface, buf, needed, out req2, IntPtr.Zero))
                            path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    if (string.IsNullOrEmpty(path)) continue;

                    DsDevice dev = Probe(path);
                    if (dev != null) result.Add(dev);
                }
            }
            finally
            {
                Native.SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }

        private static DsDevice Probe(string path)
        {
            IntPtr h = Native.CreateFileW(path, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE,
                IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == new IntPtr(Native.INVALID_HANDLE_VALUE)) return null;
            try
            {
                Native.HIDD_ATTRIBUTES attr = new Native.HIDD_ATTRIBUTES();
                attr.Size = Marshal.SizeOf(typeof(Native.HIDD_ATTRIBUTES));
                if (!Native.HidD_GetAttributes(h, ref attr)) return null;
                if (attr.VendorID != VID_SONY) return null;
                if (attr.ProductID != PID_DUALSENSE && attr.ProductID != PID_DUALSENSE_EDGE) return null;

                IntPtr pp;
                if (!Native.HidD_GetPreparsedData(h, out pp)) return null;
                Native.HIDP_CAPS caps = new Native.HIDP_CAPS();
                int st = Native.HidP_GetCaps(pp, ref caps);
                Native.HidD_FreePreparsedData(pp);
                if (st != Native.HIDP_STATUS_SUCCESS) return null;

                // 只取手柄主集合（Usage Page 1, Usage 5）
                if (caps.UsagePage != 0x01 || caps.Usage != 0x05) return null;

                DsDevice dev = new DsDevice();
                dev.Path = path;
                dev.VendorId = attr.VendorID;
                dev.ProductId = attr.ProductID;
                dev.IsEdge = attr.ProductID == PID_DUALSENSE_EDGE;
                dev.InputReportLen = caps.InputReportByteLength;
                dev.OutputReportLen = caps.OutputReportByteLength;
                dev.FeatureReportLen = caps.FeatureReportByteLength;
                // USB 输入报告 64 字节；蓝牙 78 字节（路径里也带蓝牙 HID 服务的 UUID）
                dev.IsBluetooth = caps.InputReportByteLength == 78 ||
                    path.IndexOf("00001124-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase) >= 0;
                dev.IsVirtual = !dev.IsBluetooth && IsVirtualVdsDevice(path);
                return dev;
            }
            finally
            {
                Native.CloseHandle(h);
            }
        }

        private static bool IsVirtualVdsDevice(string hidPath)
        {
            // vDS 虚拟 USB 设备的父链最终挂在 USBIP 虚拟主控制器（ROOT\USB\...）下；
            // 真实插线的 DualSense 父链会走到 PCI/ACPI 的真实 USB 主控制器。
            try
            {
                string s = hidPath ?? "";
                if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s.Substring(4);
                int cut = s.LastIndexOf("#{", StringComparison.Ordinal);
                if (cut >= 0) s = s.Substring(0, cut);
                string instanceId = s.Replace('#', '\\');
                uint devInst;
                if (Native.CM_Locate_DevNodeW(out devInst, instanceId, 0) != 0) return false;
                var sb = new System.Text.StringBuilder(512);
                for (int depth = 0; depth < 10; depth++)
                {
                    sb.Length = 0;
                    if (Native.CM_Get_Device_IDW(devInst, sb, (uint)sb.Capacity, 0) == 0)
                    {
                        string id = sb.ToString();
                        if (id.StartsWith(@"ROOT\USB\", StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    uint parent;
                    if (Native.CM_Get_Parent(out parent, devInst, 0) != 0) break;
                    devInst = parent;
                }
            }
            catch { }
            return false;
        }

        /// <summary>取当前可见的 USB（含 vDS 虚拟 USB）DualSense。</summary>
        public static DsDevice FindUsb()
        {
            List<DsDevice> all = Enumerate();
            for (int i = 0; i < all.Count; i++)
                if (!all[i].IsBluetooth) return all[i];
            return null;
        }

        /// <summary>取 vDS 创建的虚拟 USB DualSense（蓝牙模式）。</summary>
        public static DsDevice FindVirtualUsb()
        {
            List<DsDevice> all = Enumerate();
            for (int i = 0; i < all.Count; i++)
                if (!all[i].IsBluetooth && all[i].IsVirtual) return all[i];
            return null;
        }

        /// <summary>取真实 USB 插线的 DualSense（有线模式）。</summary>
        public static DsDevice FindWiredUsb()
        {
            List<DsDevice> all = Enumerate();
            for (int i = 0; i < all.Count; i++)
                if (!all[i].IsBluetooth && !all[i].IsVirtual) return all[i];
            return null;
        }

        /// <summary>取当前可见的蓝牙 DualSense。</summary>
        public static DsDevice FindBluetooth()
        {
            List<DsDevice> all = Enumerate();
            for (int i = 0; i < all.Count; i++)
                if (all[i].IsBluetooth) return all[i];
            return null;
        }
    }

    /// <summary>异步读取 DualSense 输入报告，解析加速度计（用于原生触觉客观验证）。</summary>
    public sealed class DsReader : IDisposable
    {
        public struct AccelSample { public double T; public short X, Y, Z; }

        private IntPtr handle = new IntPtr(Native.INVALID_HANDLE_VALUE);
        private Thread thread;
        private volatile bool running;
        private readonly List<AccelSample> samples = new List<AccelSample>();
        private readonly object gate = new object();
        private System.Diagnostics.Stopwatch clock;
        private int inLen;
        public volatile int ReportCount;
        public volatile bool IsUsb;

        public bool Open(DsDevice dev)
        {
            handle = Native.CreateFileW(dev.Path, Native.GENERIC_READ,
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle == new IntPtr(Native.INVALID_HANDLE_VALUE)) return false;
            inLen = Math.Max(dev.InputReportLen, 64);
            IsUsb = !dev.IsBluetooth;
            return true;
        }

        public void Start(System.Diagnostics.Stopwatch sw)
        {
            clock = sw;
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        private void Loop()
        {
            byte[] buf = new byte[inLen];
            while (running)
            {
                int n;
                if (!Native.ReadFile(handle, buf, inLen, out n, IntPtr.Zero)) { Thread.Sleep(5); continue; }
                int off = -1;
                if (buf[0] == 0x31 && n >= 29) off = 23;        // 蓝牙 0x31：accel 在 report[23..29)
                else if (buf[0] == 0x01 && n >= 28) off = 22;   // USB 0x01：accel 在 report[22..28)
                if (off < 0) continue;

                AccelSample s = new AccelSample();
                s.T = clock.Elapsed.TotalMilliseconds;
                s.X = (short)(buf[off] | (buf[off + 1] << 8));
                s.Y = (short)(buf[off + 2] | (buf[off + 3] << 8));
                s.Z = (short)(buf[off + 4] | (buf[off + 5] << 8));
                lock (gate) { if (samples.Count < 40000) samples.Add(s); }
                ReportCount++;
            }
        }

        public List<AccelSample> Snapshot()
        {
            lock (gate) { return new List<AccelSample>(samples); }
        }

        public void Stop()
        {
            running = false;
            if (thread != null) thread.Join(500);
            if (handle != new IntPtr(Native.INVALID_HANDLE_VALUE))
            {
                Native.CloseHandle(handle);
                handle = new IntPtr(Native.INVALID_HANDLE_VALUE);
            }
        }

        public void Dispose() { Stop(); }
    }
}