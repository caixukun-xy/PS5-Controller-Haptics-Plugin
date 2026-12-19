using System;
using System.Threading;

namespace DS5Haptics
{
    /// <summary>
    /// 自适应扳机（Trigger FFB）：同样是 vDS 虚拟 USB 手柄的 HID 输出报告 0x02（47 字节状态负载）。
    /// 负载布局（与 ds5_protocol.h vds_set_state_data 一致）：
    ///   [0]  valid_flag0：bit2(0x04)=允许右扳机效果，bit3(0x08)=允许左扳机效果，bit0=1 保持 vDS 默认
    ///   [10..20] right_trigger_ffb 11 字节；[21..31] left_trigger_ffb 11 字节
    ///   [38] valid_flag2：0x04 保持 vDS 默认的「改进震动模拟」位
    /// 11 字节效果块编码与微软官方 GameInput DualSenseHelper.h（MIT）一致：
    ///   Off        : mode=0x05
    ///   Feedback   : mode=0x21  [1..2]=区段掩码(bit position..9)  [3..6]=每区 3bit 力度(level-1)
    ///   Weapon     : mode=0x25  [1..2]=(1<<start)|(1<<end)  [3]=力度-1
    ///   Vibration  : mode=0x26  [1..2]=区段掩码  [3..6]=每区 3bit 振幅(amp-1)  [9]=频率
    /// 写入后 vDS 按 valid 位合并进内部状态并立刻经蓝牙转发给实体手柄（和游戏下发扳机效果是同一条路）。
    /// </summary>
    public static class TriggerControl
    {
        public const int EffectSize = 11;
        public const byte ModeOff = 0x05;
        public const byte ModeFeedback = 0x21;
        public const byte ModeWeapon = 0x25;
        public const byte ModeVibration = 0x26;

        /// <summary>关闭效果（11 字节）。</summary>
        public static byte[] Off()
        {
            byte[] e = new byte[EffectSize];
            e[0] = ModeOff;
            return e;
        }

        /// <summary>Feedback：从 position 区段（0~9）到扳机拉满是同一档阻力，strength 1~8。</summary>
        public static byte[] Feedback(int position, int strength)
        {
            byte[] e = new byte[EffectSize];
            e[0] = ModeFeedback;
            SetZones(e, position, strength);
            return e;
        }

        /// <summary>Weapon：在 start~end 区段（2~7 / start+1~8）出现一道“扳机卡点”，strength 1~8。</summary>
        public static byte[] Weapon(int startPosition, int endPosition, int strength)
        {
            byte[] e = new byte[EffectSize];
            e[0] = ModeWeapon;
            int mask = (1 << startPosition) | (1 << endPosition);
            e[1] = (byte)(mask & 0xFF);
            e[2] = (byte)((mask >> 8) & 0xFF);
            e[3] = (byte)(strength - 1);
            return e;
        }

        /// <summary>Vibration：从 position 区段（0~9）到拉满持续震动，amplitude 1~8，frequency 1~255（协议单位）。</summary>
        public static byte[] Vibration(int position, int amplitude, int frequency)
        {
            byte[] e = new byte[EffectSize];
            e[0] = ModeVibration;
            SetZones(e, position, amplitude);
            e[9] = (byte)frequency;
            return e;
        }

        private static void SetZones(byte[] effect, int position, int level)
        {
            if (position < 0) position = 0;
            if (position > 9) position = 9;
            if (level < 1) level = 1;
            if (level > 8) level = 8;
            int mask = 0;
            uint levels = 0;
            for (int zone = position; zone < 10; zone++)
            {
                mask |= 1 << zone;
                levels |= (uint)(level - 1) << (3 * zone);
            }
            effect[1] = (byte)(mask & 0xFF);
            effect[2] = (byte)((mask >> 8) & 0xFF);
            for (int i = 0; i < 4; i++)
                effect[3 + i] = (byte)((levels >> (8 * i)) & 0xFF);
        }

        /// <summary>下发扳机效果：right/left 传 11 字节效果块；传 null 表示这一侧本次不动。</summary>
        public static bool SetEffects(byte[] right, byte[] left, out string error)
        {
            error = "";
            if (right == null && left == null) { error = "没有效果"; return false; }
            byte[] payload = new byte[47];
            payload[0] = 0x01;                                   // 保持 vDS 默认：震动模拟开、不切经典震动
            if (right != null)
            {
                if (right.Length != EffectSize) { error = "右扳机效果长度错误"; return false; }
                payload[0] |= 0x04;                              // allow_right_trigger_ffb
                Array.Copy(right, 0, payload, 10, EffectSize);
            }
            if (left != null)
            {
                if (left.Length != EffectSize) { error = "左扳机效果长度错误"; return false; }
                payload[0] |= 0x08;                              // allow_left_trigger_ffb
                Array.Copy(left, 0, payload, 21, EffectSize);
            }
            payload[38] = 0x04;                                  // 保持「改进震动模拟」位
            return LightControl.SendState(payload, out error);
        }
    }

    /// <summary>托盘菜单里的「测试自适应扳机」：R2 阻力 + L2 震动，保持几秒后自动松开（不管手柄有没有被按着都清掉效果）。</summary>
    public static class TriggerTest
    {
        public static bool Run(int holdMs, out string detail)
        {
            detail = "";
            string err;
            byte[] right = TriggerControl.Feedback(3, 8);        // 前 30% 自由行程，之后直到拉满都有高阻力
            byte[] left = TriggerControl.Vibration(2, 8, 10);    // 20% 之后开始持续震动
            if (!TriggerControl.SetEffects(right, left, out err))
            {
                detail = "下发失败: " + err;
                return false;
            }
            Thread.Sleep(holdMs);
            if (!TriggerControl.SetEffects(TriggerControl.Off(), TriggerControl.Off(), out err))
            {
                detail = "自动释放失败: " + err;
                return false;
            }
            detail = "R2=阻力(20%起 力度8) L2=震动(幅度8 频率10)，保持 " + holdMs + "ms 后已自动释放";
            return true;
        }
    }
}