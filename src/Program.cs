using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DS5Haptics
{
    /// <summary>极简配置：%LocalAppData%\DS5Haptics\config.ini（开机自启 + 灯光模式/自定义颜色）。</summary>
    public sealed class Config
    {
        public bool AutoStart = true;
        public string LightMode = LightControl.ModeGame; // game=跟随游戏 / battery=电量显示 / custom=自定义 / off=关闭
        public int LightColor = 0xA050FF;                 // 自定义灯条颜色 0xRRGGBB（默认紫）
        public string UiTheme = "light";                  // 托盘菜单配色：light=白 / dark=黑
        public string HapticMode = "native";              // 震动模式：native=原生（手柄触觉）/ adaptive=适配（音频转震动）

        public static Config Current = Load();

        private static string Dir { get { return Installer.InstallDir; } }
        private static string FilePath { get { return Path.Combine(Dir, "config.ini"); } }

        public static Config Load()
        {
            Config c = new Config();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string line in File.ReadAllLines(FilePath))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = line.Substring(eq + 1).Trim();
                        if (k == "autostart") c.AutoStart = v == "1" || v.ToLowerInvariant() == "true";
                        else if (k == "light_mode")
                        {
                            string m = v.ToLowerInvariant();
                            if (LightControl.IsValidMode(m)) c.LightMode = m;
                        }
                        else if (k == "light_color")
                        {
                            int rgb;
                            if (int.TryParse(v, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out rgb))
                                c.LightColor = rgb & 0xFFFFFF;
                        }
                        else if (k == "ui_theme")
                        {
                            string t = v.ToLowerInvariant();
                            if (t == "dark" || t == "light") c.UiTheme = t;
                        }
                        else if (k == "haptic_mode")
                        {
                            string hm = v.ToLowerInvariant();
                            if (HapticModes.IsValid(hm)) c.HapticMode = hm;
                        }
                    }
                }
            }
            catch { }
            return c;
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath,
                    "autostart=" + (Current.AutoStart ? "1" : "0") + "\r\n" +
                    "light_mode=" + Current.LightMode + "\r\n" +
                    "light_color=" + (Current.LightColor & 0xFFFFFF).ToString("X6") + "\r\n" +
                    "ui_theme=" + Current.UiTheme + "\r\n" +
                    "haptic_mode=" + Current.HapticMode + "\r\n");
            }
            catch { }
        }
    }

    /// <summary>日志文件：%LocalAppData%\DS5Haptics\DS5Haptics.log</summary>
    public static class Log
    {
        private static readonly object gate = new object();
        public static bool Echo;
        public static StringBuilder CliBuffer = new StringBuilder();

        public static string LogPath { get { return Path.Combine(Installer.InstallDir, "DS5Haptics.log"); } }

        public static void Info(string msg)
        {
            string line = DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + "  " + msg;
            if (Echo) { lock (CliBuffer) CliBuffer.AppendLine(line); }
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Installer.InstallDir);
                    FileInfo fi = new FileInfo(LogPath);
                    if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                    File.AppendAllText(LogPath, line + "\r\n");
                }
                catch { }
            }
        }
    }

    /// <summary>安装/自启管理：把 exe 复制到 LocalAppData 并写入 HKCU Run 键。</summary>
    public static class Installer
    {
        public static readonly string InstallDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DS5Haptics");
        public static readonly string InstallExe = Path.Combine(InstallDir, "DS5Haptics.exe");
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "DS5BluetoothHaptics";

        public static string GetRunValue()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return null;
                    return k.GetValue(RunName) as string;
                }
            }
            catch { return null; }
        }

        public static void SetAutoStart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunName, "\"" + InstallExe + "\"");
                    else k.DeleteValue(RunName, false);
                }
            }
            catch (Exception ex) { Log.Info("写开机自启失败: " + ex.Message); }
        }

        /// <summary>把自身复制到 LocalAppData 并注册开机自启，再启动安装后的副本。返回 true 表示已切换到副本。</summary>
        public static bool EnsureInstalledAndStarted()
        {
            string cur = Application.ExecutablePath;
            if (string.Equals(cur, InstallExe, StringComparison.OrdinalIgnoreCase))
            {
                if (Config.Current.AutoStart) SetAutoStart(true);
                return false;
            }
            try
            {
                Directory.CreateDirectory(InstallDir);
                bool needCopy = !File.Exists(InstallExe);
                if (!needCopy)
                {
                    FileInfo a = new FileInfo(cur), b = new FileInfo(InstallExe);
                    needCopy = a.Length != b.Length || a.LastWriteTimeUtc > b.LastWriteTimeUtc.AddSeconds(1);
                }
                if (needCopy) File.Copy(cur, InstallExe, true);
                if (Config.Current.AutoStart) SetAutoStart(true);
                Process.Start(new ProcessStartInfo(InstallExe, "--tray") { UseShellExecute = false });
                return true;
            }
            catch (Exception ex)
            {
                Log.Info("自安装失败: " + ex.Message);
                return false;
            }
        }

        public static void Uninstall()
        {
            SetAutoStart(false);
            try
            {
                string cur = Process.GetCurrentProcess().MainModule.FileName;
                if (Directory.Exists(InstallDir) && !string.Equals(cur, InstallExe, StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(InstallDir, true);
            }
            catch { }
        }
    }

    public static class Diag
    {
        public static int Run()
        {
            Log.Echo = true;
            Log.Info("=== DIAG ===");
            Log.Info("exe: " + Process.GetCurrentProcess().MainModule.FileName);
            Log.Info("installExe: " + Installer.InstallExe + "  exists=" + File.Exists(Installer.InstallExe));
            Log.Info("runKey: " + (Installer.GetRunValue() ?? "(none)"));
            Log.Info("vDS installed: " + Vds.IsInstalled + "  dir=" + Vds.InstallDir + "  service=" + Vds.ServiceStatus());
            string so, se;
            int code = Vds.RunCtl("list-targets", out so, out se);
            Log.Info("vdsctl list-targets exit=" + code + " out=" + (so ?? "").Trim().Replace("\n", " | ") + " err=" + (se ?? "").Trim());
            code = Vds.RunCtl("list", out so, out se);
            Log.Info("vdsctl list exit=" + code + " out=" + (so ?? "").Trim().Replace("\n", " | ") + " err=" + (se ?? "").Trim());

            List<DsDevice> hid = DualSense.Enumerate();
            Log.Info("可见 DualSense HID 数量: " + hid.Count);
            for (int i = 0; i < hid.Count; i++)
                Log.Info("  [" + i + "] bt=" + hid[i].IsBluetooth + " vds=" + hid[i].IsVirtual + " edge=" + hid[i].IsEdge +
                    " in=" + hid[i].InputReportLen + " out=" + hid[i].OutputReportLen + " " + hid[i].Path);

            int seen;
            int raw = BatteryMonitor.SampleOnce(1500, out seen);
            if (raw >= 0)
                Log.Info("battery: raw=0x" + raw.ToString("X2") + " level=" + (raw & 0x0F) + " state=0x" + ((raw >> 4) & 0x0F).ToString("X") +
                    " -> " + BatteryMonitor.ParseCapacity(raw) + "% (reports seen=" + seen + ")");
            else
                Log.Info("battery: 未读到 (reports seen=" + seen + ")");
            Log.Info("light: mode=" + Config.Current.LightMode + " custom=" + LightControl.Hex(Config.Current.LightColor) +
                " batteryColor=" + LightControl.Hex(LightControl.BatteryColor(BatteryMonitor.ParseCapacity(raw >= 0 ? raw : 0), BatteryMonitor.ParseState(raw >= 0 ? raw : 0))));

            List<AudioEndpoint> eps = WasapiRender.ListRenderEndpoints();
            Log.Info("活动播放端点: " + eps.Count);
            for (int i = 0; i < eps.Count; i++)
                Log.Info("  [" + i + "] " + eps[i].Name + "  " + eps[i].Channels + "ch " + eps[i].SampleRate + "Hz " +
                    eps[i].Bits + "bit " + (eps[i].IsFloat ? "float" : "int"));
            Log.Info("=== END DIAG ===");
            Cli.Flush();
            return 0;
        }
    }

    public static class Cli
    {
        public static void Init()
        {
            try
            {
                if (Native.AttachConsole(-1))
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
            }
            catch { }
        }

        public static void Flush()
        {
            string text;
            lock (Log.CliBuffer) text = Log.CliBuffer.ToString();
            try
            {
                Directory.CreateDirectory(Installer.InstallDir);
                File.WriteAllText(Path.Combine(Installer.InstallDir, "cli-out.txt"), text, Encoding.UTF8);
            }
            catch { }
            try { Console.Write(text); } catch { }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            if (mode == "--diag") { Cli.Init(); return Diag.Run(); }
            if (mode == "--haptictest")
            {
                Cli.Init();
                Log.Echo = true;
                HapticTestResult r = HapticTest.Run(true);
                Log.Info("RESULT: " + (r.Pass ? "PASS" : "FAIL") + " — " + r.Title + " — " + r.Detail);
                Cli.Flush();
                return r.Pass ? 0 : 1;
            }
            if (mode == "--triggertest")
            {
                Cli.Init();
                Log.Echo = true;
                Log.Info("=== TRIGGER TEST ===");
                string detail;
                bool ok = TriggerTest.Run(5000, out detail);
                Log.Info("triggertest: " + (ok ? "OK" : "FAIL") + " — " + detail);
                Cli.Flush();
                return ok ? 0 : 1;
            }
            if (mode == "--attach")
            {
                Cli.Init();
                Log.Echo = true;
                string detail; bool pipeOk;
                string a = Vds.EnsureRegistered(out detail, out pipeOk);
                Log.Info("attach: " + (a ?? "(失败)") + " — " + detail);
                Cli.Flush();
                return a != null ? 0 : 1;
            }
            if (mode == "--uninstall") { Installer.Uninstall(); return 0; }

            bool created;
            Mutex mutex = new Mutex(true, "Local\\DS5HapticsTray", out created);
            if (!created) return 0;

            if (Installer.EnsureInstalledAndStarted())
            {
                GC.KeepAlive(mutex);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayApp());
            GC.KeepAlive(mutex);
            return 0;
        }
    }
}