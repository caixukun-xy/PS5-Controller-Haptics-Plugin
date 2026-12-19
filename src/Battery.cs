using System;
using System.Threading;

namespace DS5Haptics
{
    /// <summary>
    /// 电量监视：读取虚拟 USB DualSense 的输入报告（report id 0x01，64 字节）。
    /// 电池字节在 report[53]（与索尼 DualSense USB 报告布局一致：低 4 位=电量档位 0~10，每档 10%；高 4 位=充电状态）。
    /// 高 4 位：0=放电中，1=充电中，2=已充满，0xA/0xB=未充电（电压/温度保护或超范围），0xF=未知。
    /// vDS 会把蓝牙 0x31 报告的完整负载原样转进 USB 0x01 报告，所以这个字节对蓝牙连接同样有效。
    /// </summary>
    public sealed class BatteryMonitor
    {
        public volatile int Capacity = -1;    // -1 = 未知（手柄未连接 / 尚未收到报告）
        public volatile int ChargeState = -1; // 见类注释
        public volatile int RawByte = -1;
        public volatile string LastError = "";

        private Thread thread;
        private volatile bool running;

        private const int kBatteryIndex = 53; // USB report 0x01 的电池状态字节

        public void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "DS5Battery";
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            if (thread != null)
            {
                try { thread.Join(300); } catch { }
                thread = null;
            }
        }

        public static int ParseCapacity(int b)
        {
            int level = b & 0x0F;
            int st = (b >> 4) & 0x0F;
            if (st == 0x2) return 100;                       // 已充满
            if (st == 0xA || st == 0xB || st == 0xF) return -1; // 异常/未充电，不给百分比
            if (level > 10) return -1;
            int cap = level * 10 + 5;                        // 每档 10%，取档位中点（与 Linux 官方驱动一致）
            return cap > 100 ? 100 : cap;
        }

        public static int ParseState(int b) { return (b >> 4) & 0x0F; }

        private void Loop()
        {
            byte[] buf = new byte[64];
            while (running)
            {
                DsDevice dev = null;
                try { dev = DualSense.FindUsb(); } catch { }
                if (dev == null)
                {
                    Capacity = -1; ChargeState = -1; RawByte = -1;
                    Thread.Sleep(1000);
                    continue;
                }
                IntPtr h = Native.CreateFileW(dev.Path, Native.GENERIC_READ,
                    Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
                if (h == new IntPtr(Native.INVALID_HANDLE_VALUE))
                {
                    Thread.Sleep(500);
                    continue;
                }
                try
                {
                    while (running)
                    {
                        int n;
                        if (!Native.ReadFile(h, buf, buf.Length, out n, IntPtr.Zero))
                        {
                            break; // 设备断开（手柄蓝牙掉线）：跳出后重新枚举
                        }
                        if (n >= kBatteryIndex + 1 && buf[0] == 0x01)
                        {
                            int b = buf[kBatteryIndex];
                            RawByte = b;
                            ChargeState = ParseState(b);
                            Capacity = ParseCapacity(b);
                        }
                    }
                }
                catch (Exception ex) { LastError = ex.Message; }
                finally
                {
                    Native.CloseHandle(h);
                }
                Capacity = -1; ChargeState = -1; RawByte = -1;
                Thread.Sleep(300);
            }
        }

        /// <summary>一次性采样（供 --diag 自检用）：最多等 timeoutMs 毫秒，返回读到的电池状态字节，超时返回 -1。</summary>
        public static int SampleOnce(int timeoutMs, out int reportsSeen)
        {
            reportsSeen = 0;
            DsDevice dev = DualSense.FindUsb();
            if (dev == null) return -1;
            IntPtr h = Native.CreateFileW(dev.Path, Native.GENERIC_READ,
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == new IntPtr(Native.INVALID_HANDLE_VALUE)) return -1;
            try
            {
                byte[] buf = new byte[64];
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                while (DateTime.UtcNow < deadline)
                {
                    int n;
                    if (!Native.ReadFile(h, buf, buf.Length, out n, IntPtr.Zero)) break;
                    if (n <= 0) break;
                    reportsSeen++;
                    if (n >= kBatteryIndex + 1 && buf[0] == 0x01) return buf[kBatteryIndex];
                    if (reportsSeen > 400) break;
                }
                return -1;
            }
            finally { Native.CloseHandle(h); }
        }

        public string StatusWord()
        {
            switch (ChargeState)
            {
                case 0: return "放电中";
                case 1: return "充电中";
                case 2: return "已充满";
                case 0xA:
                case 0xB: return "未充电";
                default: return "";
            }
        }
    }
}