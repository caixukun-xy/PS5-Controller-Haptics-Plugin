using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace DS5Haptics
{
    public sealed class VdsTarget
    {
        public string Address = "";
        public string Name = "";
        public bool Online;
        public bool Registered;
    }

    public sealed class VdsController
    {
        public string Address = "";
        public string Path = "";
        public string Profile = "";
        public bool Connected;
    }

    /// <summary>与 vDS（开源虚拟有线 DualSense 桥）交互：查服务状态、调 vdsctl、自动注册手柄。</summary>
    public static class Vds
    {
        public static string InstallDir
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"Software\vDS\Setup"))
                    {
                        string dir = k != null ? k.GetValue("InstallDir") as string : null;
                        if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "vdsctl.exe"))) return dir;
                    }
                }
                catch { }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "vDS");
            }
        }

        public static string VdsctlExe { get { return Path.Combine(InstallDir, "vdsctl.exe"); } }
        public static bool IsInstalled { get { return File.Exists(VdsctlExe); } }

        /// <summary>vdsd 服务状态："Running" / "Stopped" / "NotInstalled"。</summary>
        public static string ServiceStatus()
        {
            try
            {
                using (ServiceController sc = new ServiceController("vdsd"))
                {
                    return sc.Status == ServiceControllerStatus.Running ? "Running" : "Stopped";
                }
            }
            catch (InvalidOperationException) { return "NotInstalled"; }
            catch { return "Unknown"; }
        }

        public static int RunCtl(string args, out string stdout, out string stderr, int timeoutMs = 5000)
        {
            stdout = ""; stderr = "";
            string exe = VdsctlExe;
            if (!File.Exists(exe)) { stderr = "vdsctl.exe 不存在"; return -1; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                using (Process p = Process.Start(psi))
                {
                    string so = p.StandardOutput.ReadToEnd();
                    string se = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } stderr = "vdsctl 超时"; return -2; }
                    stdout = so; stderr = se;
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { stderr = ex.Message; return -1; }
        }

        private static string JsonStr(string line, string key)
        {
            string pat = "\"" + key + "\":\"";
            int i = line.IndexOf(pat, StringComparison.Ordinal);
            if (i < 0) return "";
            i += pat.Length;
            int e = line.IndexOf('"', i);
            return e < 0 ? "" : line.Substring(i, e - i);
        }

        private static bool JsonBool(string line, string key)
        {
            string pat = "\"" + key + "\":";
            int i = line.IndexOf(pat, StringComparison.Ordinal);
            if (i < 0) return false;
            int v = i + pat.Length;
            return v + 4 <= line.Length && string.Compare(line, v, "true", 0, 4, StringComparison.OrdinalIgnoreCase) == 0;
        }

        /// <summary>列出所有配对过的蓝牙 DualSense 及其注册/在线状态。</summary>
        public static List<VdsTarget> ListTargets()
        {
            int code;
            return ListTargets(out code);
        }

        public static List<VdsTarget> ListTargets(out int exitCode)
        {
            List<VdsTarget> list = new List<VdsTarget>();
            string so, se;
            exitCode = RunCtl("list-targets", out so, out se);
            if (exitCode != 0) return list;
            foreach (string raw in so.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] != '{') continue;
                VdsTarget t = new VdsTarget();
                t.Address = JsonStr(line, "address");
                if (t.Address.Length == 0) continue;
                t.Name = JsonStr(line, "name");
                t.Online = JsonBool(line, "online");
                t.Registered = JsonBool(line, "registered");
                list.Add(t);
            }
            return list;
        }

        /// <summary>列出已注册（attach 过）的手柄。</summary>
        public static List<VdsController> List()
        {
            int code;
            return List(out code);
        }

        public static List<VdsController> List(out int exitCode)
        {
            List<VdsController> list = new List<VdsController>();
            string so, se;
            exitCode = RunCtl("list", out so, out se);
            if (exitCode != 0) return list;
            foreach (string raw in so.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] != '{') continue;
                VdsController c = new VdsController();
                c.Address = JsonStr(line, "address");
                if (c.Address.Length == 0) continue;
                c.Path = JsonStr(line, "path");
                c.Profile = JsonStr(line, "profile");
                c.Connected = JsonBool(line, "connected");
                list.Add(c);
            }
            return list;
        }

        /// <summary>
        /// 确保至少一个 DualSense 已注册（相当于一次性的 vdsctl attach）。
        /// 已注册则直接返回地址；返回 null 表示未注册成功（detail 记录原因，pipeOk 表示能否连上 vdsd 控制管道）。
        /// 注意：不能带 --ports 参数（vdsd 0.4.0 在 attach 校验端口时会误报 no allowed virtual port，留空表示任意端口）。
        /// </summary>
        public static string EnsureRegistered(out string detail, out bool pipeOk)
        {
            detail = "";
            pipeOk = false;
            if (!IsInstalled) { detail = "未安装 vDS"; return null; }

            int code;
            List<VdsController> ctrls = List(out code);
            if (code != 0)
            {
                detail = "vdsctl 连不上 vdsd 控制管道（普通权限被系统拒绝，属正常现象，服务注册已持久化）";
                return null;
            }
            pipeOk = true;
            for (int i = 0; i < ctrls.Count; i++)
                if (ctrls[i].Address.Length > 0) { detail = "已注册 " + ctrls[i].Address; return ctrls[i].Address; }

            List<VdsTarget> targets = ListTargets(out code);
            if (code != 0) { pipeOk = false; detail = "vdsctl list-targets 失败"; return null; }
            if (targets.Count == 0) { detail = "未发现配对过的 DualSense（先用蓝牙连一次手柄）"; return null; }

            // 优先在线的那只；没在线的也照样注册（开机后手柄连上时 vdsd 会自动建虚拟手柄）
            VdsTarget pick = targets[0];
            for (int i = 0; i < targets.Count; i++)
                if (targets[i].Online) { pick = targets[i]; break; }

            string profile = (pick.Name.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0) ? "dse" : "ds5";
            string so, se;
            code = RunCtl("attach " + pick.Address + " --profile " + profile, out so, out se);
            detail = "attach " + pick.Address + " (" + pick.Name + ") exit=" + code +
                " out=" + (so ?? "").Trim() + " err=" + (se ?? "").Trim();
            if ((so ?? "").IndexOf("\"OK\":true", StringComparison.Ordinal) >= 0) return pick.Address;
            return null;
        }
    }
}