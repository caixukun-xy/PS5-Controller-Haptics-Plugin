using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DS5Haptics
{
    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int numFramesToRead, out int flags, out long devicePosition, out long qpcPosition);
        [PreserveSig] int ReleaseBuffer(int numFramesRead);
        [PreserveSig] int GetNextPacketSize(out int numFramesInNextPacket);
    }

    public static class HapticModes
    {
        public const string Native = "native";
        public const string Adaptive = "adaptive";
        public static bool IsValid(string m) { return m == Native || m == Adaptive; }
        public static string Normalize(string m) { return m == Adaptive ? Adaptive : Native; }
    }

    /// <summary>
    /// 适配模式：给没有做 DualSense 原生触觉的游戏用。
    /// 抓「系统默认播放设备」正在播放的混音（WASAPI Loopback，不改默认输出、游戏声音照常从音响/耳机出），
    /// 提取其中 30~150Hz 的低频冲击成分，转成左右音圈波形，实时写进虚拟 DualSense 声卡的 3/4 声道。
    /// 后面走 vDS → 蓝牙的链路和原生模式完全一样；不做原声直通，只输出低频触觉。
    /// </summary>
    public sealed class AdaptiveHaptic
    {
        private volatile bool running;
        private Thread renderThread;
        private Thread captureThread;

        public volatile bool RenderActive;
        public volatile bool CaptureActive;
        public volatile string CaptureDevice = "";
        public volatile string LastError = "";
        public volatile float PeakOut;   // 最近一个音频包合成的触觉峰值（0~1），供测试/诊断
        public volatile float PeakIn;    // 最近一个音频包抓到的输入峰值
        public volatile int SourceRate;
        public volatile int TargetRate = 48000;
        public volatile int SourceChannels;
        public long FramesRendered;

        private readonly HapticRing ring = new HapticRing(4800); // 100ms 环形缓冲，多出来的丢旧保新

        public void Start()
        {
            if (running) return;
            running = true;
            LastError = "";
            renderThread = new Thread(RenderLoop);
            renderThread.IsBackground = true;
            renderThread.Name = "DS5AdaptiveRender";
            renderThread.Start();
            captureThread = new Thread(CaptureLoop);
            captureThread.IsBackground = true;
            captureThread.Name = "DS5AdaptiveCapture";
            captureThread.Start();
            Log.Info("[adapt] 适配引擎启动（抓默认播放设备混音 → 3/4 声道）");
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            try { if (captureThread != null) captureThread.Join(1200); } catch { }
            try { if (renderThread != null) renderThread.Join(1200); } catch { }
            ring.Clear();
            RenderActive = false;
            CaptureActive = false;
            PeakOut = 0; PeakIn = 0;
            Log.Info("[adapt] 适配引擎已停止");
        }

        // ---------------- 音频抓取 ----------------

        private void CaptureLoop()
        {
            Native.CoInitializeEx(IntPtr.Zero, 0);
            Native.timeBeginPeriod(1);
            while (running)
            {
                IMMDeviceEnumerator en = null;
                IMMDevice dev = null;
                IAudioClient client = null;
                IAudioCaptureClient cap = null;
                IntPtr pFmt = IntPtr.Zero;
                try
                {
                    en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                    int hr = en.GetDefaultAudioEndpoint(0 /*eRender*/, 0 /*eConsole*/, out dev);
                    if (hr != 0 || dev == null) { dev = null; hr = en.GetDefaultAudioEndpoint(0, 1 /*eMultimedia*/, out dev); }
                    if (hr != 0 || dev == null) { Thread.Sleep(500); continue; }

                    Guid iidClient = typeof(IAudioClient).GUID;
                    object o;
                    hr = dev.Activate(ref iidClient, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o);
                    if (hr != 0 || o == null) { Thread.Sleep(500); continue; }
                    client = (IAudioClient)o;

                    hr = client.GetMixFormat(out pFmt);
                    if (hr != 0 || pFmt == IntPtr.Zero) { Thread.Sleep(500); continue; }

                    int ch, rate, blockAlign, bits;
                    bool isFloat;
                    ParseFormat(pFmt, out ch, out rate, out blockAlign, out bits, out isFloat);
                    bool f32 = isFloat && bits == 32;
                    bool i16 = !isFloat && bits == 16;
                    bool i32 = !isFloat && bits >= 24;
                    if (ch < 1 || rate < 8000 || blockAlign <= 0 || (!f32 && !i16 && !i32))
                    {
                        if (LastError != "capture-format")
                            Log.Info("[adapt] 默认播放设备混音格式不支持: " + ch + "ch " + rate + "Hz " + bits + "bit float=" + isFloat);
                        LastError = "capture-format";
                        Marshal.FreeCoTaskMem(pFmt); pFmt = IntPtr.Zero;
                        Thread.Sleep(1000);
                        continue;
                    }

                    hr = client.Initialize(0 /*SHARED*/, 0x00020000 /*LOOPBACK*/, 1000000, 0, pFmt, IntPtr.Zero);
                    if (hr != 0) hr = client.Initialize(0, 0x00020000, 0, 0, pFmt, IntPtr.Zero);
                    Marshal.FreeCoTaskMem(pFmt); pFmt = IntPtr.Zero;
                    if (hr != 0)
                    {
                        if (LastError != "capture-init")
                            Log.Info("[adapt] 初始化声音抓取失败 (0x" + hr.ToString("X8") + ")");
                        LastError = "capture-init";
                        Thread.Sleep(800);
                        continue;
                    }

                    Guid iidCap = typeof(IAudioCaptureClient).GUID;
                    hr = client.GetService(ref iidCap, out o);
                    if (hr != 0 || o == null) { Thread.Sleep(500); continue; }
                    cap = (IAudioCaptureClient)o;

                    AudioEndpoint dep = WasapiRender.GetDefaultRenderEndpoint();
                    CaptureDevice = dep != null ? (dep.Name ?? "") : "";
                    SourceRate = rate;
                    SourceChannels = ch;
                    hr = client.Start();
                    if (hr != 0) { Thread.Sleep(500); continue; }
                    CaptureActive = true;
                    LastError = "";
                    Log.Info("[adapt] 正在监听默认播放设备: " + CaptureDevice + "  " + ch + "ch " + rate + "Hz " + bits + "bit " + (isFloat ? "float" : "int"));

                    HapticSynth synth = new HapticSynth(rate);
                    double rsAcc = 0;
                    float rsPrevL = 0, rsPrevR = 0;
                    bool rsInit = false;
                    float[] rbL = new float[8192];
                    float[] rbR = new float[8192];

                    while (running)
                    {
                        int packet;
                        if (cap.GetNextPacketSize(out packet) != 0) break;
                        if (packet <= 0) { Thread.Sleep(2); continue; }

                        IntPtr data;
                        int frames, flags;
                        long devPos, qpcPos;
                        if (cap.GetBuffer(out data, out frames, out flags, out devPos, out qpcPos) != 0) break;
                        if (frames > 0)
                        {
                            bool silent = (flags & 0x2) != 0 || data == IntPtr.Zero;
                            ProcessPacket(synth, data, frames, silent, ch, blockAlign, f32, i16, i32, rate,
                                ref rsAcc, ref rsPrevL, ref rsPrevR, ref rsInit, rbL, rbR);
                        }
                        cap.ReleaseBuffer(frames);
                    }
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    Log.Info("[adapt] 抓取异常: " + ex.Message);
                }
                finally
                {
                    CaptureActive = false;
                    if (pFmt != IntPtr.Zero) { try { Marshal.FreeCoTaskMem(pFmt); } catch { } }
                    try { if (cap != null) Marshal.ReleaseComObject(cap); } catch { }
                    try { if (client != null) { try { client.Stop(); } catch { } Marshal.ReleaseComObject(client); } } catch { }
                    try { if (dev != null) Marshal.ReleaseComObject(dev); } catch { }
                    try { if (en != null) Marshal.ReleaseComObject(en); } catch { }
                }
                if (running) Thread.Sleep(400);
            }
            Native.timeEndPeriod(1);
            Native.CoUninitialize();
        }

        private void ProcessPacket(HapticSynth synth, IntPtr data, int frames, bool silent,
            int ch, int blockAlign, bool f32, bool i16, bool i32, int srcRate,
            ref double rsAcc, ref float rsPrevL, ref float rsPrevR, ref bool rsInit,
            float[] rbL, float[] rbR)
        {
            int dstRate = TargetRate;
            if (dstRate < 8000) dstRate = 48000;
            int total = frames * ch;

            float[] fb = null;
            short[] sb = null;
            int[] ib = null;
            if (!silent)
            {
                if (f32) { fb = new float[total]; Marshal.Copy(data, fb, 0, total); }
                else if (i16) { sb = new short[total]; Marshal.Copy(data, sb, 0, total); }
                else { ib = new int[total]; Marshal.Copy(data, ib, 0, total); }
            }

            double ratio = (double)srcRate / dstRate; // 每个输出间隔对应的输入样本数
            bool sameRate = srcRate == dstRate;
            int maxOut = sameRate ? frames : (int)(frames / ratio) + 64;
            if (maxOut > rbL.Length) { rbL = new float[maxOut + 64]; rbR = new float[maxOut + 64]; }
            int outCount = 0;
            float inPeak = 0, outPeak = 0;
            int sampleBytes = blockAlign / ch;

            for (int i = 0; i < frames; i++)
            {
                float l = 0f, r = 0f;
                if (!silent)
                {
                    if (ch == 1)
                    {
                        l = r = Decode(f32, i16, fb, sb, ib, i);
                    }
                    else
                    {
                        l = Decode(f32, i16, fb, sb, ib, i * ch);
                        r = Decode(f32, i16, fb, sb, ib, i * ch + 1);
                        if (ch >= 6)
                        {
                            // 5.1：加中置和 LFE（低音炮）的低频冲击
                            float c = Decode(f32, i16, fb, sb, ib, i * ch + 2);
                            float lfe = Decode(f32, i16, fb, sb, ib, i * ch + 3);
                            l += 0.45f * c + 0.85f * lfe;
                            r += 0.45f * c + 0.85f * lfe;
                        }
                        else if (ch == 4)
                        {
                            float bl = Decode(f32, i16, fb, sb, ib, i * ch + 2);
                            float br = Decode(f32, i16, fb, sb, ib, i * ch + 3);
                            l += 0.30f * bl;
                            r += 0.30f * br;
                        }
                    }
                }
                float al = l < 0 ? -l : l, ar = r < 0 ? -r : r;
                if (al > inPeak) inPeak = al;
                if (ar > inPeak) inPeak = ar;
                if (l > 1f) l = 1f; else if (l < -1f) l = -1f;
                if (r > 1f) r = 1f; else if (r < -1f) r = -1f;

                float ol, or;
                synth.Process(l, r, out ol, out or);

                if (sameRate)
                {
                    rbL[outCount] = ol; rbR[outCount] = or; outCount++;
                }
                else
                {
                    if (!rsInit) { rsPrevL = ol; rsPrevR = or; rsInit = true; rsAcc = 0; }
                    else
                    {
                        while (rsAcc < 1.0 && outCount < rbL.Length)
                        {
                            double a = rsAcc;
                            rbL[outCount] = (float)(rsPrevL + (ol - rsPrevL) * a);
                            rbR[outCount] = (float)(rsPrevR + (or - rsPrevR) * a);
                            outCount++;
                            rsAcc += ratio;
                        }
                        rsAcc -= 1.0;
                        rsPrevL = ol; rsPrevR = or;
                    }
                }
            }

            if (outCount > 0)
            {
                for (int i = 0; i < outCount; i++)
                {
                    float v = rbL[i] < 0 ? -rbL[i] : rbL[i];
                    if (v > outPeak) outPeak = v;
                    v = rbR[i] < 0 ? -rbR[i] : rbR[i];
                    if (v > outPeak) outPeak = v;
                }
                ring.Push(rbL, rbR, outCount);
            }
            PeakIn = inPeak;
            PeakOut = outPeak;
        }

        private static float Decode(bool f32, bool i16, float[] fb, short[] sb, int[] ib, int idx)
        {
            if (f32) return fb[idx];
            if (i16) return sb[idx] / 32768f;
            return (float)(ib[idx] / 2147483648.0);
        }

        private static void ParseFormat(IntPtr pFmt, out int ch, out int rate, out int blockAlign, out int bits, out bool isFloat)
        {
            int tag = Marshal.ReadInt16(pFmt, 0) & 0xFFFF;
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

        // ---------------- 写虚拟 DualSense 声卡 3/4 声道 ----------------

        private void RenderLoop()
        {
            Native.CoInitializeEx(IntPtr.Zero, 0);
            Native.timeBeginPeriod(1);
            while (running)
            {
                IMMDeviceEnumerator en = null;
                IMMDevice dev = null;
                IAudioClient client = null;
                IAudioRenderClient render = null;
                IntPtr pFmt = IntPtr.Zero;
                try
                {
                    AudioEndpoint ep = WasapiRender.FindDualSenseEndpoint();
                    if (ep == null)
                    {
                        RenderActive = false;
                        Thread.Sleep(600);
                        continue;
                    }

                    en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                    int hr = en.GetDevice(ep.Id, out dev);
                    if (hr != 0 || dev == null) { Thread.Sleep(500); continue; }

                    Guid iidClient = typeof(IAudioClient).GUID;
                    object o;
                    hr = dev.Activate(ref iidClient, 23, IntPtr.Zero, out o);
                    if (hr != 0 || o == null) { Thread.Sleep(500); continue; }
                    client = (IAudioClient)o;

                    hr = client.GetMixFormat(out pFmt);
                    if (hr != 0 || pFmt == IntPtr.Zero) { Thread.Sleep(500); continue; }

                    int ch, rate, blockAlign, bits;
                    bool isFloat;
                    ParseFormat(pFmt, out ch, out rate, out blockAlign, out bits, out isFloat);
                    bool f32 = isFloat && bits == 32;
                    bool i16 = !isFloat && bits == 16;
                    bool i32 = !isFloat && bits >= 24;
                    if (ch < 4)
                    {
                        if (LastError != "render-channels")
                            Log.Info("[adapt] 虚拟声卡只有 " + ch + " 声道，需要四声道才能写 3/4 声道");
                        LastError = "render-channels";
                        Marshal.FreeCoTaskMem(pFmt); pFmt = IntPtr.Zero;
                        Thread.Sleep(1000);
                        continue;
                    }
                    if (!f32 && !i16 && !i32)
                    {
                        if (LastError != "render-format")
                            Log.Info("[adapt] 虚拟声卡混音格式不支持: " + bits + "bit float=" + isFloat);
                        LastError = "render-format";
                        Marshal.FreeCoTaskMem(pFmt); pFmt = IntPtr.Zero;
                        Thread.Sleep(1000);
                        continue;
                    }

                    TargetRate = rate;
                    hr = client.Initialize(0 /*SHARED*/, 0, 0, 0, pFmt, IntPtr.Zero);
                    if (hr != 0) hr = client.Initialize(0, 0, 2000000, 0, pFmt, IntPtr.Zero);
                    Marshal.FreeCoTaskMem(pFmt); pFmt = IntPtr.Zero;
                    if (hr != 0)
                    {
                        if (LastError != "render-init")
                            Log.Info("[adapt] 打开虚拟声卡失败 (0x" + hr.ToString("X8") + ")");
                        LastError = "render-init";
                        Thread.Sleep(800);
                        continue;
                    }

                    int bufFrames;
                    hr = client.GetBufferSize(out bufFrames);
                    if (hr != 0 || bufFrames <= 0) { Thread.Sleep(500); continue; }

                    Guid iidRender = typeof(IAudioRenderClient).GUID;
                    hr = client.GetService(ref iidRender, out o);
                    if (hr != 0 || o == null) { Thread.Sleep(500); continue; }
                    render = (IAudioRenderClient)o;

                    hr = client.Start();
                    if (hr != 0) { Thread.Sleep(500); continue; }
                    ring.Clear();
                    RenderActive = true;
                    LastError = "";
                    Log.Info("[adapt] 虚拟声卡输出就绪: " + ep.Name + "  " + ch + "ch " + rate + "Hz " + bits + "bit " + (isFloat ? "float" : "int"));

                    float[] pullL = new float[bufFrames];
                    float[] pullR = new float[bufFrames];
                    float[] fbuf = f32 ? new float[bufFrames * ch] : null;
                    byte[] bbuf = f32 ? null : new byte[bufFrames * blockAlign];

                    while (running)
                    {
                        int padding;
                        if (client.GetCurrentPadding(out padding) != 0) break;
                        int avail = bufFrames - padding;
                        if (avail <= 0) { Thread.Sleep(1); continue; }

                        IntPtr data;
                        hr = render.GetBuffer(avail, out data);
                        if (hr != 0 || data == IntPtr.Zero) break;

                        int got = ring.Pull(pullL, pullR, avail);
                        if (got == 0) PeakOut = 0f;

                        if (f32)
                        {
                            Array.Clear(fbuf, 0, avail * ch);
                            for (int i = 0; i < got; i++)
                            {
                                fbuf[i * ch + 2] = pullL[i];
                                fbuf[i * ch + 3] = pullR[i];
                            }
                            Marshal.Copy(fbuf, 0, data, avail * ch);
                        }
                        else
                        {
                            Array.Clear(bbuf, 0, avail * blockAlign);
                            int sampleBytes = blockAlign / ch;
                            for (int i = 0; i < got; i++)
                            {
                                int baseOff = i * blockAlign + 2 * sampleBytes;
                                if (i16)
                                {
                                    WriteInt16(bbuf, baseOff, pullL[i]);
                                    WriteInt16(bbuf, baseOff + sampleBytes, pullR[i]);
                                }
                                else
                                {
                                    WriteInt32(bbuf, baseOff, pullL[i]);
                                    WriteInt32(bbuf, baseOff + sampleBytes, pullR[i]);
                                }
                            }
                            Marshal.Copy(bbuf, 0, data, avail * blockAlign);
                        }
                        render.ReleaseBuffer(avail, 0);
                        FramesRendered += got;
                    }
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    Log.Info("[adapt] 输出异常: " + ex.Message);
                }
                finally
                {
                    RenderActive = false;
                    if (pFmt != IntPtr.Zero) { try { Marshal.FreeCoTaskMem(pFmt); } catch { } }
                    try { if (render != null) Marshal.ReleaseComObject(render); } catch { }
                    try { if (client != null) { try { client.Stop(); } catch { } Marshal.ReleaseComObject(client); } } catch { }
                    try { if (dev != null) Marshal.ReleaseComObject(dev); } catch { }
                    try { if (en != null) Marshal.ReleaseComObject(en); } catch { }
                }
                if (running) Thread.Sleep(400);
            }
            Native.timeEndPeriod(1);
            Native.CoUninitialize();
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

    /// <summary>单精度环形缓冲：抓取线程写合成后的触觉波形（目标采样率），渲染线程取走。</summary>
    internal sealed class HapticRing
    {
        private readonly float[] al, ar;
        private readonly int cap;
        private int rd, wr, cnt;
        private readonly object gate = new object();

        public HapticRing(int capacity)
        {
            cap = Math.Max(64, capacity);
            al = new float[cap];
            ar = new float[cap];
        }

        public void Clear()
        {
            lock (gate) { rd = wr = cnt = 0; }
        }

        public void Push(float[] l, float[] r, int n)
        {
            lock (gate)
            {
                for (int i = 0; i < n; i++)
                {
                    if (cnt == cap) { rd = (rd + 1) % cap; cnt--; }
                    al[wr] = l[i]; ar[wr] = r[i];
                    wr = (wr + 1) % cap;
                    cnt++;
                }
            }
        }

        public int Pull(float[] l, float[] r, int max)
        {
            lock (gate)
            {
                int n = Math.Min(max, cnt);
                for (int i = 0; i < n; i++)
                {
                    l[i] = al[rd]; r[i] = ar[rd];
                    rd = (rd + 1) % cap;
                }
                cnt -= n;
                return n;
            }
        }
    }

    /// <summary>
    /// 音频 → 触觉合成：低频带通（30~150Hz）→ 包络/瞬态检测 → 冲击门控 → 软饱和。
    /// 只让爆炸、枪声、撞击、脚步等低频冲击明显触发，持续的人声/旋律基本不震。
    /// </summary>
    internal sealed class HapticSynth
    {
        private struct Biquad
        {
            public double b0, b1, b2, a1, a2, z1, z2;
            public double Process(double x)
            {
                double y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2;
                z2 = b2 * x - a2 * y;
                return y;
            }
            public static Biquad LowPass(double rate, double freq, double q)
            {
                Biquad f = new Biquad();
                double w0 = 2 * Math.PI * freq / rate;
                double cos = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2 * q);
                double a0 = 1 + alpha;
                f.b0 = (1 - cos) / 2 / a0;
                f.b1 = (1 - cos) / a0;
                f.b2 = f.b0;
                f.a1 = -2 * cos / a0;
                f.a2 = (1 - alpha) / a0;
                return f;
            }
            public static Biquad HighPass(double rate, double freq, double q)
            {
                Biquad f = new Biquad();
                double w0 = 2 * Math.PI * freq / rate;
                double cos = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2 * q);
                double a0 = 1 + alpha;
                f.b0 = (1 + cos) / 2 / a0;
                f.b1 = -(1 + cos) / a0;
                f.b2 = f.b0;
                f.a1 = -2 * cos / a0;
                f.a2 = (1 - alpha) / a0;
                return f;
            }
        }

        private Biquad hpL, lp1L, lp2L, hpR, lp1R, lp2R;
        private double fastL, slowL, impL, fastR, slowR, impR;
        private readonly double fastDecay, slowCoef, impDecay;

        public double GainBase = 1.2;    // 持续低频底座增益（轻微）
        public double GainImpact = 14.0; // 瞬态冲击附加增益（强）
        public double OutputScale = 0.9;

        public HapticSynth(int rate)
        {
            double r = Math.Max(8000, rate);
            hpL = Biquad.HighPass(r, 30, 0.707);
            lp1L = Biquad.LowPass(r, 150, 0.707);
            lp2L = Biquad.LowPass(r, 150, 0.707);
            hpR = hpL; lp1R = lp1L; lp2R = lp2L;
            fastDecay = Math.Exp(-1.0 / (0.025 * r)); // 快包络释放 25ms
            slowCoef = 1.0 - Math.Exp(-1.0 / (0.40 * r)); // 慢包络 400ms（跟踪持续低音底噪）
            impDecay = Math.Exp(-1.0 / (0.18 * r)); // 冲击保持 180ms 衰减
        }

        public void Process(float inL, float inR, out float outL, out float outR)
        {
            double l = lp2L.Process(lp1L.Process(hpL.Process(inL)));
            double r = lp2R.Process(lp1R.Process(hpR.Process(inR)));

            double al = l < 0 ? -l : l;
            fastL = al > fastL ? al : fastL * fastDecay;
            slowL += (al - slowL) * slowCoef;
            double ratioL = fastL / (slowL + 0.003);
            double targetL = (ratioL - 1.35) / 1.4;
            if (targetL < 0) targetL = 0; else if (targetL > 1) targetL = 1;
            if (fastL < 0.006) targetL = 0;
            impL = targetL > impL ? targetL : impL * impDecay;
            double driveL = l * (GainBase + GainImpact * impL) * Gate(fastL);

            double ar = r < 0 ? -r : r;
            fastR = ar > fastR ? ar : fastR * fastDecay;
            slowR += (ar - slowR) * slowCoef;
            double ratioR = fastR / (slowR + 0.003);
            double targetR = (ratioR - 1.35) / 1.4;
            if (targetR < 0) targetR = 0; else if (targetR > 1) targetR = 1;
            if (fastR < 0.006) targetR = 0;
            impR = targetR > impR ? targetR : impR * impDecay;
            double driveR = r * (GainBase + GainImpact * impR) * Gate(fastR);

            outL = (float)(SoftSat(driveL) * OutputScale);
            outR = (float)(SoftSat(driveR) * OutputScale);
        }

        private static double Gate(double env)
        {
            const double lo = 0.004, hi = 0.020;
            if (env <= lo) return 0;
            if (env >= hi) return 1;
            double t = (env - lo) / (hi - lo);
            return t * t * (3 - 2 * t);
        }

        private static double SoftSat(double x)
        {
            if (x > 3) return 1;
            if (x < -3) return -1;
            return x * (27 + x * x) / (27 + 9 * x * x);
        }
    }
}