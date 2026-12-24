using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DS5Haptics
{
    /// <summary>
    /// 灯条控制：向 vDS 虚拟 USB DualSense 的主 HID 集合写「输出报告 0x02」（48 字节 = 1 字节报告 ID + 47 字节状态）。
    /// vDS 收到后按 valid 位把灯条 RGB 合并进内部状态，并立刻经蓝牙 0x31 / 0x36 状态包转发给实体手柄——这就是索尼原厂的灯条通路。
    /// 报告里只打开灯光相关的 valid 位（valid_flag1 bit2 = 灯条颜色），
    /// 其余位保持 vDS 上电默认值（valid_flag0=0x01：震动模拟开、不切经典震动；valid_flag2=0x04：改进震动模拟），
    /// 不去碰音量/音频路由/音频控制/扳机/静音灯等字段，避免干扰正在工作的原生触觉与自适应扳机。
    /// </summary>
    public static class LightControl
    {
        public const string ModeGame = "game";                 // 不干预：跟随游戏/系统自己的灯光
        public const string ModeBattery = "battery";           // 灯条颜色 = 手柄电量（常亮）
        public const string ModeBatteryPulse = "battery_pulse"; // 灯条颜色 = 手柄电量（呼吸）
        public const string ModeCustom = "custom";             // 灯条颜色 = 用户自定义（常亮）
        public const string ModeCustomPulse = "custom_pulse";  // 灯条颜色 = 用户自定义（呼吸）
        public const string ModeRainbow = "rainbow";           // 彩虹流光
        public const string ModeOff = "off";                   // 关闭灯条

        public const int PulsePeriodMs = 2400;   // 呼吸周期
        public const int RainbowPeriodMs = 6000; // 彩虹转一圈的周期

        public static bool IsValidMode(string mode)
        {
            return mode == ModeGame || mode == ModeBattery || mode == ModeBatteryPulse ||
                   mode == ModeCustom || mode == ModeCustomPulse || mode == ModeRainbow || mode == ModeOff;
        }

        public static bool IsAnimated(string mode)
        {
            return mode == ModeBatteryPulse || mode == ModeCustomPulse || mode == ModeRainbow;
        }

        public static int Rgb(byte r, byte g, byte b) { return (r << 16) | (g << 8) | b; }

        public static string Hex(int rgb) { return "#" + (rgb & 0xFFFFFF).ToString("X6"); }

        public static string ModeWord(string mode)
        {
            switch (mode)
            {
                case ModeBattery: return "电量常亮";
                case ModeBatteryPulse: return "电量呼吸";
                case ModeCustom: return "自定义颜色";
                case ModeCustomPulse: return "自定义呼吸";
                case ModeRainbow: return "彩虹流光";
                case ModeOff: return "关闭灯条";
                default: return "跟随游戏";
            }
        }

        /// <summary>按电量档位给出灯条颜色（0xRRGGBB）。</summary>
        public static int BatteryColor(int capacity, int chargeState)
        {
            if (chargeState == 1) return Rgb(0, 120, 255);    // 充电中：蓝色
            if (chargeState == 2) return Rgb(0, 255, 80);     // 已充满：绿色
            if (capacity < 0) return Rgb(0, 120, 255);        // 未知（刚连上/异常字节）：蓝色
            if (capacity >= 80) return Rgb(0, 220, 60);       // 80% 以上：绿色
            if (capacity >= 60) return Rgb(150, 255, 0);      // 60~70%：黄绿
            if (capacity >= 40) return Rgb(255, 200, 0);      // 40~50%：黄色
            if (capacity >= 20) return Rgb(255, 110, 0);      // 20~30%：橙色
            return Rgb(255, 0, 0);                            // 10% 及以下：红色
        }

        /// <summary>模式的基础色（不含呼吸/流动的逐帧变化）；彩虹/跟随游戏返回 -1。</summary>
        public static int BaseColor(string mode, int capacity, int chargeState, int customColor)
        {
            switch (mode)
            {
                case ModeBattery:
                case ModeBatteryPulse: return BatteryColor(capacity, chargeState);
                case ModeCustom:
                case ModeCustomPulse: return customColor & 0xFFFFFF;
                case ModeOff: return 0;
                default: return -1;
            }
        }

        /// <summary>某个模式在 tMs 时刻的灯条颜色。返回 -1 表示不控制（跟随游戏）。</summary>
        public static int ComputeColor(string mode, long tMs, int capacity, int chargeState, int customColor)
        {
            switch (mode)
            {
                case ModeOff: return 0;
                case ModeBattery: return BatteryColor(capacity, chargeState);
                case ModeBatteryPulse:
                    return ScaleColor(BatteryColor(capacity, chargeState), PulseFactor(tMs));
                case ModeCustom: return customColor & 0xFFFFFF;
                case ModeCustomPulse:
                    return ScaleColor(customColor & 0xFFFFFF, PulseFactor(tMs));
                case ModeRainbow: return Rainbow(tMs);
                default: return -1;
            }
        }

        /// <summary>呼吸亮度系数：0.12 ~ 1.0 平滑起伏（余弦）。</summary>
        public static double PulseFactor(long tMs)
        {
            double phase = (double)(tMs % PulsePeriodMs) / PulsePeriodMs;
            double s = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * phase);
            return 0.12 + 0.88 * s;
        }

        public static int ScaleColor(int rgb, double factor)
        {
            if (factor < 0) factor = 0;
            if (factor > 1) factor = 1;
            int r = (int)Math.Round(((rgb >> 16) & 0xFF) * factor);
            int g = (int)Math.Round(((rgb >> 8) & 0xFF) * factor);
            int b = (int)Math.Round((rgb & 0xFF) * factor);
            if (r > 255) r = 255;
            if (g > 255) g = 255;
            if (b > 255) b = 255;
            return (r << 16) | (g << 8) | b;
        }

        /// <summary>彩虹流光：色相匀速转一圈（满饱和、满亮度）。</summary>
        public static int Rainbow(long tMs)
        {
            double hue = (double)(tMs % RainbowPeriodMs) * 360.0 / RainbowPeriodMs;
            double h = hue / 60.0;
            int sector = (int)Math.Floor(h) % 6;
            double f = h - Math.Floor(h);
            byte q = (byte)Math.Round(255 * (1 - f));
            byte t = (byte)Math.Round(255 * f);
            switch (sector)
            {
                case 0: return Rgb(255, t, 0);
                case 1: return Rgb(q, 255, 0);
                case 2: return Rgb(0, 255, t);
                case 3: return Rgb(0, q, 255);
                case 4: return Rgb(t, 0, 255);
                default: return Rgb(255, 0, q);
            }
        }

        private static string cachedPath;
        private static int cachedOutLen;
        private static bool cachedWired;
        private static DateTime nextWiredProbeUtc = DateTime.MinValue;

        /// <summary>设备插拔时调用：清掉探测节流，下一次发送立刻重新判断有线/蓝牙目标。</summary>
        public static void InvalidateTargetProbe() { nextWiredProbeUtc = DateTime.MinValue; }

        private static void SelectTarget(DsDevice dev)
        {
            bool wired = !dev.IsBluetooth && !dev.IsVirtual;
            bool changed = cachedPath != dev.Path;
            cachedPath = dev.Path;
            cachedOutLen = dev.OutputReportLen;
            cachedWired = wired;
            nextWiredProbeUtc = DateTime.UtcNow.AddMilliseconds(400);
            if (changed) Log.Info("灯条目标 -> " + (wired ? "有线 USB 手柄" : "vDS 虚拟手柄"));
        }

        /// <summary>把 47 字节的 vds_set_state_data 负载包成 USB 输出报告（首字节 0x02）写给手柄。
        /// 有线时直接写真实 USB 手柄（vDS 蓝牙状态覆盖不了固件的充电指示）；蓝牙时写 vDS 虚拟 USB 手柄。
        /// 记住上次成功的设备路径（动效 12 帧/秒时省掉每次枚举 HID 的几十毫秒）；打不开或插拔后重新枚举。</summary>
        public static bool SendState(byte[] payload, out string error)
        {
            return SendState(payload, false, out error);
        }

        public static bool SendState(byte[] payload, bool suppressWiredPlayerLed, out string error)
        {
            error = "";
            try
            {
                if (payload == null || payload.Length != 47) { error = "负载长度错误"; return false; }

                // 尚未锁定有线设备时，最多每 400ms 查一次真实 USB 手柄，插线后尽快接管灯条。
                if (!cachedWired && DateTime.UtcNow >= nextWiredProbeUtc)
                {
                    nextWiredProbeUtc = DateTime.UtcNow.AddMilliseconds(400);
                    DsDevice wired = DualSense.FindWiredUsb();
                    if (wired != null)
                    {
                        string werr;
                        if (TryWritePath(wired.Path, wired.OutputReportLen, payload, true, suppressWiredPlayerLed, out werr))
                        {
                            SelectTarget(wired);
                            return true;
                        }
                        error = werr;
                        return false;
                    }
                }

                if (cachedPath != null)
                {
                    string cachedErr;
                    if (TryWritePath(cachedPath, cachedOutLen, payload, cachedWired, suppressWiredPlayerLed, out cachedErr)) return true;
                    // 路径失效（手柄重连/拔线/虚拟设备重建）：清缓存，走重新枚举
                    cachedPath = null;
                    cachedWired = false;
                }
                DsDevice dev = DualSense.FindWiredUsb();
                if (dev == null) dev = DualSense.FindUsb();
                if (dev == null) { error = "手柄未就绪"; return false; }
                bool devWired = !dev.IsBluetooth && !dev.IsVirtual;
                string err2;
                if (TryWritePath(dev.Path, dev.OutputReportLen, payload, devWired, suppressWiredPlayerLed, out err2))
                {
                    SelectTarget(dev);
                    return true;
                }
                error = err2;
                return false;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        private static bool TryWritePath(string path, int outputReportLen, byte[] payload, bool wired, bool suppressWiredPlayerLed, out string error)
        {
            error = "";
            IntPtr h = Native.CreateFileW(path, Native.GENERIC_WRITE,
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h == new IntPtr(Native.INVALID_HANDLE_VALUE))
            {
                error = "打开设备失败 " + Marshal.GetLastWin32Error();
                return false;
            }
            try
            {
                int len = outputReportLen > 48 ? outputReportLen : 48;
                byte[] buf = new byte[len];
                buf[0] = 0x02;                                   // USB 输出报告 ID
                Array.Copy(payload, 0, buf, 1, 47);
                if (wired && suppressWiredPlayerLed)
                {
                    // 插线瞬间手柄还在做自己的开机/充电动画，先只写灯条，别抢玩家灯，避免玩家灯闪。
                    buf[2] &= 0xEF;                              // 清 valid_flag1 的玩家灯允许位
                }
                int written;
                if (!Native.WriteFile(h, buf, buf.Length, out written, IntPtr.Zero))
                {
                    error = "写入失败 " + Marshal.GetLastWin32Error();
                    return false;
                }
                if (written != buf.Length) { error = "写入不完整 " + written + "/" + buf.Length; return false; }
                return true;
            }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>给虚拟 USB 手柄发送一次灯条颜色（只置灯条颜色 valid 位，其余保持 vDS 默认）。</summary>
        public static bool SetColor(int rgb, out string error)
        {
            return SetColor(rgb, false, out error);
        }

        /// <summary>发送灯条颜色，并把玩家指示灯固定为中间一颗（Player 1）。</summary>
        public static bool SetColor(int rgb, bool suppressWiredPlayerLed, out string error)
        {
            byte[] payload = new byte[47];
            payload[0] = 0x01;                                       // valid_flag0：保持 vDS 默认（震动模拟开、不切经典震动）
            payload[1] = 0x04 | 0x10;                                // valid_flag1：灯条颜色 + 允许玩家指示灯
            payload[38] = 0x04;                                      // valid_flag2：保持「改进震动模拟」位
            payload[43] = 0x04;                                      // player_leds：只亮中间一颗（Player 1）
            payload[44] = (byte)((rgb >> 16) & 0xFF);                // led_red
            payload[45] = (byte)((rgb >> 8) & 0xFF);                 // led_green
            payload[46] = (byte)(rgb & 0xFF);                        // led_blue
            return SendState(payload, suppressWiredPlayerLed, out error);
        }
    }

    /// <summary>
    /// 灯光守护线程：
    /// - 「跟随游戏」：完全不写，交还给游戏/系统自己控制。
    /// - 常亮模式：每 2 秒重发一次（游戏里被游戏改掉会自动夺回）；电量档位变化或改了设置立刻生效。
    /// - 动效模式（电量呼吸 / 自定义呼吸 / 彩虹流光）：约 12 帧/秒逐帧刷新颜色，同样能夺回控制权。
    /// 写入失败（手柄没开/未连接）时静默退避，每 0.5 秒重试一次。
    /// </summary>
    public sealed class LightKeeper
    {
        private const int ReassertMs = 2000;   // 常亮模式定期重发间隔
        private const int RetryMs = 500;       // 未成功 / 目标色变化时的最快重试间隔
        private const int FrameMs = 80;        // 动效帧间隔（12.5 帧/秒；再快只会让 vdsd.log 变大，观感提升很小）

        private readonly BatteryMonitor battery;
        private Thread thread;
        private volatile bool running;
        private volatile bool kick;
        private long playerLedResumeUtcTicks;

        public LightKeeper(BatteryMonitor battery) { this.battery = battery; }

        public void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "DS5Light";
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            if (thread != null) { try { thread.Join(400); } catch { } thread = null; }
        }

        /// <summary>立刻按当前设置重发一次（切换模式 / 改颜色 / 插拔手柄时调用）。</summary>
        /// <remarks>不再做连续脉冲：USB 插拔通知到达时 HID 已经就绪，立即写一次即可。
        /// 随后 1.2 秒内先不抢玩家灯，避免和手柄刚插线的开机灯效互相覆盖。</remarks>
        public void Kick()
        {
            Interlocked.Exchange(ref playerLedResumeUtcTicks, DateTime.UtcNow.AddMilliseconds(1200).Ticks);
            kick = true;
        }

        private void Loop()
        {
            Stopwatch clock = Stopwatch.StartNew();
            int lastOk = -1;            // 上次成功写入的颜色；-1 = 还没有
            DateTime lastTry = DateTime.MinValue;
            bool healthy = true;
            bool hiRes = false;         // 动效期间临时申请 1ms 定时器精度，保证 12 帧/秒稳
            string lastLoggedKey = "";
            int lastBatteryColor = -1;
            long lastBatteryKnownMs = -1;
            int lastBatteryState = -1;
            long batteryStateSinceMs = 0;

            try
            {
                while (running)
                {
                    int sleepMs = 60;
                    try
                    {
                        string mode = Config.Current.LightMode;
                        bool animated = LightControl.IsAnimated(mode);
                        if (animated && !hiRes) { Native.timeBeginPeriod(1); hiRes = true; }
                        else if (!animated && hiRes) { Native.timeEndPeriod(1); hiRes = false; }

                        long nowMs = clock.ElapsedMilliseconds;
                        int cap = battery.Capacity;
                        int state = battery.ChargeState;
                        if (state != lastBatteryState)
                        {
                            lastBatteryState = state;
                            batteryStateSinceMs = nowMs;
                        }
                        // 充电状态刚切换的前 1 秒先按放电颜色走，避免插拔线瞬间闪一下蓝色充电灯。
                        int effState = state;
                        if (state == 1 && cap >= 0 && nowMs - batteryStateSinceMs < 1000) effState = 0;

                        bool batteryMode = (mode == LightControl.ModeBattery || mode == LightControl.ModeBatteryPulse);
                        int color;
                        if (batteryMode && cap < 0 && lastBatteryColor < 0)
                        {
                            // 第一帧电量还没读到：先不写灯，避免启动/切换瞬间按“未知=蓝”闪一下。
                            color = -1;
                        }
                        else if (batteryMode && cap < 0 && lastBatteryColor >= 0 && nowMs - lastBatteryKnownMs < 2500)
                        {
                            // 刚插拔线时电量字节会短暂读不到：先保持上一次颜色，别闪蓝。
                            color = mode == LightControl.ModeBatteryPulse
                                ? LightControl.ScaleColor(lastBatteryColor, LightControl.PulseFactor(nowMs))
                                : lastBatteryColor;
                        }
                        else
                        {
                            color = LightControl.ComputeColor(mode, nowMs, cap, effState, Config.Current.LightColor);
                            if (batteryMode && cap >= 0)
                            {
                                lastBatteryColor = LightControl.BatteryColor(cap, effState);
                                lastBatteryKnownMs = nowMs;
                            }
                        }
                        if (!batteryMode) { lastBatteryColor = -1; lastBatteryKnownMs = -1; }

                        if (color >= 0)
                        {
                            bool forced = kick;
                            if (forced) kick = false;
                            double since = (DateTime.UtcNow - lastTry).TotalMilliseconds;
                            int wait;
                            if (animated) wait = healthy ? FrameMs : RetryMs;
                            else wait = (color != lastOk || !healthy) ? RetryMs : ReassertMs;

                            if (forced || since >= wait)
                            {
                                bool suppressWiredPlayerLed = DateTime.UtcNow.Ticks < Interlocked.Read(ref playerLedResumeUtcTicks);
                                lastTry = DateTime.UtcNow;
                                string err;
                                bool ok = LightControl.SetColor(color, suppressWiredPlayerLed, out err);
                                if (ok)
                                {
                                    // 日志只在模式/基础颜色真正变化时记一条（动效不逐帧刷日志）
                                    string key = mode;
                                    int baseColor = LightControl.BaseColor(mode, cap, effState, Config.Current.LightColor);
                                    if (batteryMode && cap < 0 && lastBatteryColor >= 0) baseColor = lastBatteryColor;
                                    if (baseColor >= 0) key = mode + ":" + baseColor.ToString("X6");
                                    if (key != lastLoggedKey)
                                    {
                                        lastLoggedKey = key;
                                        if (baseColor >= 0)
                                            Log.Info("灯光 -> " + LightControl.ModeWord(mode) + " " + LightControl.Hex(baseColor));
                                        else
                                            Log.Info("灯光 -> " + LightControl.ModeWord(mode));
                                    }
                                    lastOk = color;
                                    healthy = true;
                                }
                                else
                                {
                                    if (healthy) Log.Info("灯光写入暂不可用: " + err);
                                    healthy = false;
                                    lastOk = -1;
                                }
                            }

                            if (animated)
                            {
                                // 睡到下一帧：先算离下一帧还差多少，再精确小睡
                                double remain = wait - (DateTime.UtcNow - lastTry).TotalMilliseconds;
                                int sl = (int)Math.Round(remain);
                                if (sl < 1) sl = 1;
                                if (sl > 20) sl = 20;
                                sleepMs = sl;
                            }
                            else sleepMs = 60;
                        }
                        else
                        {
                            // 跟随游戏：不写任何东西；清掉记录，下次切回受控模式时立刻重发
                            lastOk = -1;
                            healthy = true;
                            lastLoggedKey = "";
                            if (hiRes) { Native.timeEndPeriod(1); hiRes = false; }
                            sleepMs = 80;
                        }
                    }
                    catch { }
                    Thread.Sleep(sleepMs);
                }
            }
            finally
            {
                if (hiRes) { try { Native.timeEndPeriod(1); } catch { } }
            }
        }
    }
}