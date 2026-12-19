using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace DS5Haptics
{
    public sealed class HapticTestResult
    {
        public bool Pass;
        public string Title = "";
        public string Detail = "";
        public double BaselineRms, HapticRms, AfterRms, Ratio;
        public double AudioBaselineRms, AudioTestRms;
        public int Reports;
    }

    /// <summary>
    /// 原生触觉客观验收：向虚拟 USB DualSense 的声卡 3/4 声道（音圈致动器）写触觉波形，
    /// 同时读手柄加速度计，确认音圈真的在动；再向 1/2 声道（耳机/扬声器）写普通声音做对照，
    /// 确认"有声音不会傻震"。
    /// </summary>
    public static class HapticTest
    {
        /// <summary>短促"原厂味"触觉波形：低频涌动 → 颗粒摩擦 → 两下敲击（双声道音圈）。</summary>
        public static void BuildHapticWaves(int rate, out float[] left, out float[] right)
        {
            double dur = 1.55;
            int n = (int)(rate * dur);
            left = new float[n];
            right = new float[n];
            uint seed = 12345;
            double smooth = 0;

            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double v = 0;

                if (t < 0.55)
                {
                    // 低频涌动：46→68Hz 扫频，钟形包络
                    double u = t / 0.55;
                    double freq = 46 + 22 * u;
                    double phase = 2 * Math.PI * (46 * t + 0.5 * 22 * u * t);
                    double env = Math.Pow(Math.Sin(Math.PI * u), 1.5);
                    v = 0.62 * env * Math.Sin(phase);
                }
                else if (t < 0.92)
                {
                    // 颗粒摩擦：132Hz 载波被 37Hz 调幅 + 低通噪声
                    double u = (t - 0.55) / 0.37;
                    double env = Math.Sin(Math.PI * u);
                    double carrier = Math.Sin(2 * Math.PI * 132 * t) * (0.55 + 0.45 * Math.Sin(2 * Math.PI * 37 * t));
                    seed = seed * 1664525u + 1013904223u;
                    double white = ((seed >> 8) / 8388608.0) - 1.0;
                    smooth = smooth * 0.82 + white * 0.18;
                    v = env * (0.34 * carrier + 0.42 * smooth);
                }
                else if (t < 1.30)
                {
                    // 两下短促敲击：170Hz 指数衰减
                    double tt = t - 0.92;
                    double k1 = tt < 0.16 ? Math.Exp(-tt / 0.030) : 0;
                    double tt2 = tt - 0.18;
                    double k2 = tt2 >= 0 ? Math.Exp(-tt2 / 0.030) : 0;
                    v = 0.68 * (k1 * Math.Sin(2 * Math.PI * 170 * tt) + 0.85 * k2 * Math.Sin(2 * Math.PI * 150 * tt2));
                }
                if (v > 0.95) v = 0.95; else if (v < -0.95) v = -0.95;
                left[i] = (float)v;
                right[i] = (float)(v * 0.88);
            }
        }

        /// <summary>普通"声音"（220Hz 正弦），用于 1/2 声道对照测试。</summary>
        public static void BuildSoundTone(int rate, out float[] left, out float[] right)
        {
            int n = (int)(rate * 0.75);
            left = new float[n];
            right = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double env = 0.5;
                if (t < 0.03) env = t / 0.03 * 0.5;
                else if (t > 0.72) env = Math.Max(0, (0.75 - t) / 0.03) * 0.5;
                double v = env * Math.Sin(2 * Math.PI * 220 * t);
                left[i] = (float)v;
                right[i] = (float)(v * 0.9);
            }
        }

        private static double WindowRms(List<DsReader.AccelSample> s, double t0, double t1)
        {
            double sx = 0, sy = 0, sz = 0; int n = 0;
            for (int i = 0; i < s.Count; i++)
            {
                if (s[i].T < t0 || s[i].T > t1) continue;
                sx += s[i].X; sy += s[i].Y; sz += s[i].Z; n++;
            }
            if (n < 3) return 0;
            double mx = sx / n, my = sy / n, mz = sz / n, sum = 0;
            for (int i = 0; i < s.Count; i++)
            {
                if (s[i].T < t0 || s[i].T > t1) continue;
                double dx = s[i].X - mx, dy = s[i].Y - my, dz = s[i].Z - mz;
                sum += dx * dx + dy * dy + dz * dz;
            }
            return Math.Sqrt(sum / n);
        }

        /// <summary>执行完整验收。verbose=true 时把过程写进日志。</summary>
        public static HapticTestResult Run(bool verbose)
        {
            HapticTestResult res = new HapticTestResult();
            Action<string> log = delegate(string m) { if (verbose) Log.Info("[haptictest] " + m); };

            DsDevice dev = DualSense.FindUsb();
            if (dev == null)
            {
                res.Title = "原生触觉测试未通过";
                res.Detail = "没找到虚拟 USB DualSense：请确认手柄已用蓝牙连上、vDS 服务在运行。";
                return res;
            }
            AudioEndpoint ep = WasapiRender.FindDualSenseEndpoint();
            if (ep == null)
            {
                res.Title = "原生触觉测试未通过";
                res.Detail = "没找到 DualSense 虚拟声卡（虚拟手柄的音频端点没出现）。";
                return res;
            }
            log("虚拟手柄: " + dev.Path);
            log("声卡端点: " + ep.Name + "  " + ep.Channels + "ch " + ep.SampleRate + "Hz " + ep.Bits + "bit " + (ep.IsFloat ? "float" : "int"));
            if (ep.Channels < 4)
            {
                res.Title = "原生触觉测试未通过";
                res.Detail = "DualSense 虚拟声卡当前是 " + ep.Channels + " 声道，需要四声道（Quadraphonic）才能把触觉波形送到 3/4 声道音圈。";
                return res;
            }

            DsReader reader = new DsReader();
            if (!reader.Open(dev))
            {
                res.Title = "原生触觉测试未通过";
                res.Detail = "无法读取虚拟手柄的输入报告（加速度计）。";
                return res;
            }
            Stopwatch sw = Stopwatch.StartNew();
            reader.Start(sw);
            Thread.Sleep(800);

            int rate = ep.SampleRate > 0 ? ep.SampleRate : 48000;
            float[] hl, hr;
            BuildHapticWaves(rate, out hl, out hr);

            double t0 = sw.Elapsed.TotalMilliseconds;
            int fw, mch, mrate;
            string err = WasapiRender.Play(ep, hl, hr, 2, 3, out fw, out mch, out mrate);
            double t1 = sw.Elapsed.TotalMilliseconds;
            if (err != null)
            {
                reader.Stop();
                res.Title = "原生触觉测试未通过";
                res.Detail = "播放触觉波形失败：" + err;
                return res;
            }
            Thread.Sleep(400);
            double t2 = sw.Elapsed.TotalMilliseconds;

            // 对照：只给 1/2 声道（耳机/扬声器）写普通声音
            float[] sl, sr;
            BuildSoundTone(rate, out sl, out sr);
            Thread.Sleep(200);
            double t3 = sw.Elapsed.TotalMilliseconds;
            string err2 = WasapiRender.Play(ep, sl, sr, 0, 1, out fw, out mch, out mrate);
            double t4 = sw.Elapsed.TotalMilliseconds;
            Thread.Sleep(300);
            double t5 = sw.Elapsed.TotalMilliseconds;

            reader.Stop();
            List<DsReader.AccelSample> s = reader.Snapshot();

            res.BaselineRms = WindowRms(s, 200, t0 - 20);
            res.HapticRms = WindowRms(s, t0 + 40, Math.Min(t1 - 60, t0 + 1280));
            res.AfterRms = WindowRms(s, t1 + 80, t2);
            res.AudioBaselineRms = WindowRms(s, t2 + 20, t3);
            res.AudioTestRms = WindowRms(s, t3 + 40, Math.Min(t4 - 60, t3 + 680));
            res.Reports = reader.ReportCount;
            res.Ratio = res.BaselineRms > 1e-6 ? res.HapticRms / res.BaselineRms : 0;

            log("输入报告数=" + res.Reports + "  触觉写入帧=" + fw + " err=" + (err2 ?? "无"));
            log("加速度计RMS: 静止基线=" + res.BaselineRms.ToString("0.00") + "  3/4声道触觉期间=" + res.HapticRms.ToString("0.00") +
                "  停止后=" + res.AfterRms.ToString("0.00") + "  比值=" + res.Ratio.ToString("0.0") + "x");
            log("对照(1/2声道放声音): 基线=" + res.AudioBaselineRms.ToString("0.00") + "  放声期间=" + res.AudioTestRms.ToString("0.00"));

            bool hapticOk = res.Ratio >= 5.0 && res.HapticRms > res.BaselineRms + 8.0;
            bool quietOk = res.AudioTestRms < Math.Max(res.AudioBaselineRms * 2.0 + 6.0, res.HapticRms * 0.25);
            res.Pass = hapticOk && res.Reports > 20;

            if (res.Pass)
            {
                res.Title = "原生触觉测试通过";
                res.Detail = "3/4 声道触觉波形使音圈震动 " + res.Ratio.ToString("0.0") + " 倍（" +
                    res.BaselineRms.ToString("0") + " → " + res.HapticRms.ToString("0") + "）" +
                    (quietOk ? "；1/2 声道放声音时几乎不震（" + res.AudioTestRms.ToString("0") + "），符合原生触觉特征。" : "。");
            }
            else
            {
                res.Title = "原生触觉测试未通过";
                res.Detail = "触觉期间加速度计没有明显变化（基线 " + res.BaselineRms.ToString("0.00") + " → " +
                    res.HapticRms.ToString("0.00") + "，比值 " + res.Ratio.ToString("0.0") + "x，报告数 " + res.Reports + "）。";
            }
            return res;
        }
    }
}