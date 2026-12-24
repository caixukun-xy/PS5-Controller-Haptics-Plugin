using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DS5Haptics
{
    /// <summary>
    /// 系统托盘：零设置。vDS 服务把蓝牙 DualSense 虚拟成"插线手柄"（含 4 声道声卡），
    /// 游戏直接走索尼原生的 USB 触觉通路；托盘只负责显示状态、首次自动注册手柄、一键自检。
    /// </summary>
    public sealed class TrayApp : ApplicationContext
    {
        private readonly NotifyIcon notify;
        private readonly ContextMenuStrip menu;
        private readonly System.Windows.Forms.Timer uiTimer;
        private Icon trayIcon;
        private string trayIconKey = "";

        private ToolStripMenuItem miStatus;
        private ToolStripMenuItem miConnection;
        private ToolStripMenuItem miBattery;
        private ToolStripMenuItem miRetry;
        private ToolStripMenuItem miTest;
        private ToolStripMenuItem miTriggerTest;
        private ToolStripMenuItem miMode;
        private ToolStripMenuItem miModeNative;
        private ToolStripMenuItem miModeAdaptive;
        private ToolStripMenuItem miLight;
        private ToolStripMenuItem miLightGame;
        private ToolStripMenuItem miLightBattery;
        private ToolStripMenuItem miLightBatteryPulse;
        private ToolStripMenuItem miLightCustom;
        private ToolStripMenuItem miLightCustomPulse;
        private ToolStripMenuItem miLightRainbow;
        private ToolStripMenuItem miLightOff;
        private ToolStripMenuItem miSettings;
        private ToolStripMenuItem miAutoStart;
        private ToolStripMenuItem miThemeDark;
        private ToolStripMenuItem miThemeLight;
        private ToolStripMenuItem miLog;
        private ToolStripMenuItem miFolder;
        private Bitmap dotGray, dotBlue, dotGreen, dotOrange;
        private readonly BatteryMonitor battery = new BatteryMonitor();
        private readonly LightKeeper light;
        private readonly DeviceNotifyForm deviceNotify;
        private readonly object adaptiveGate = new object();
        private AdaptiveHaptic adaptive;

        private string lastKey = "";
        private string lastBatteryText = "";
        private DateTime lastBalloon = DateTime.MinValue;
        private DateTime lastAttachTry = DateTime.MinValue;
        private DateTime lastTick = DateTime.MinValue;
        private volatile bool testing;
        private volatile HapticTestResult pendingResult;
        private volatile bool triggerTesting;
        private volatile bool pendingTriggerDone;
        private volatile bool pendingTriggerOk;
        private volatile string pendingTriggerDetail = "";
        private bool busyRefreshing;
        private bool pipeBlocked;   // 普通权限连不上 vdsd 控制管道（vdsd.db 已持久化注册，无需再调 vdsctl）

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public TrayApp()
        {
            dotGray = MakeDot(ToneColor("gray", false));
            dotBlue = MakeDot(ToneColor("blue", false));
            dotGreen = MakeDot(ToneColor("green", false));
            dotOrange = MakeDot(ToneColor("orange", false));

            menu = new ContextMenuStrip();
            // 中文字体用微软雅黑 UI 10pt：比默认 9pt 大一点、笔画更清楚（配合 DPI 感知清单，文字按原生物理像素走 ClearType）
            try
            {
                Font uiFont = new Font("Microsoft YaHei UI", 10f);
                if (uiFont.Name == "Microsoft YaHei UI") menu.Font = uiFont;
                else menu.Font = new Font(menu.Font.FontFamily, 10f);
            }
            catch { }
            miStatus = new ToolStripMenuItem("状态：启动中…");
            miStatus.Enabled = false;
            miStatus.Font = new Font(menu.Font, FontStyle.Bold);
            miStatus.Image = dotGray;
            menu.Items.Add(miStatus);
            miBattery = new ToolStripMenuItem("电量：手柄未连接");
            miBattery.Enabled = false;
            menu.Items.Add(miBattery);
            miConnection = new ToolStripMenuItem("连接模式：检测中…");
            miConnection.Enabled = false;
            menu.Items.Add(miConnection);
            menu.Items.Add(new ToolStripSeparator());

            miRetry = new ToolStripMenuItem("重新检测连接");
            miRetry.Click += delegate { pipeBlocked = false; lastTick = DateTime.MinValue; lastAttachTry = DateTime.MinValue; RefreshState(); };
            menu.Items.Add(miRetry);

            miTest = new ToolStripMenuItem("测试原生触觉");
            miTest.Click += delegate { StartTest(); };
            menu.Items.Add(miTest);

            miTriggerTest = new ToolStripMenuItem("测试自适应扳机");
            miTriggerTest.Click += delegate { StartTriggerTest(); };
            menu.Items.Add(miTriggerTest);

            // 震动模式：原生（手柄原生触觉）/ 适配（抓系统声音转震动，给没适配手柄的游戏用）
            miMode = new ToolStripMenuItem("震动模式");
            miModeNative = new ToolStripMenuItem("原生模式");
            miModeNative.Click += delegate { SetHapticMode(HapticModes.Native); };
            miModeAdaptive = new ToolStripMenuItem("适配模式");
            miModeAdaptive.Click += delegate { SetHapticMode(HapticModes.Adaptive); };
            miMode.DropDownItems.Add(miModeNative);
            miMode.DropDownItems.Add(miModeAdaptive);
            menu.Items.Add(miMode);
            UpdateModeMenu();

            // 灯光子菜单：常亮 / 呼吸灯效 / 彩虹流光 / 自定义颜色 / 跟随游戏 / 关闭
            miLight = new ToolStripMenuItem("灯光");
            miLightGame = new ToolStripMenuItem("跟随游戏（默认）");
            miLightGame.Click += delegate { SetLightMode(LightControl.ModeGame); };
            miLightBattery = new ToolStripMenuItem("电量常亮");
            miLightBattery.Click += delegate { SetLightMode(LightControl.ModeBattery); };
            miLightBatteryPulse = new ToolStripMenuItem("电量呼吸");
            miLightBatteryPulse.Click += delegate { SetLightMode(LightControl.ModeBatteryPulse); };
            miLightCustom = new ToolStripMenuItem("自定义颜色…");
            miLightCustom.Click += delegate { PickCustomColor(); };
            miLightCustomPulse = new ToolStripMenuItem("自定义呼吸");
            miLightCustomPulse.Click += delegate { SetLightMode(LightControl.ModeCustomPulse); };
            miLightRainbow = new ToolStripMenuItem("彩虹流光");
            miLightRainbow.Click += delegate { SetLightMode(LightControl.ModeRainbow); };
            miLightOff = new ToolStripMenuItem("关闭灯条");
            miLightOff.Click += delegate { SetLightMode(LightControl.ModeOff); };
            miLight.DropDownItems.Add(miLightGame);
            miLight.DropDownItems.Add(new ToolStripSeparator());
            miLight.DropDownItems.Add(miLightBattery);
            miLight.DropDownItems.Add(miLightBatteryPulse);
            miLight.DropDownItems.Add(miLightCustom);
            miLight.DropDownItems.Add(miLightCustomPulse);
            miLight.DropDownItems.Add(miLightRainbow);
            miLight.DropDownItems.Add(new ToolStripSeparator());
            miLight.DropDownItems.Add(miLightOff);
            menu.Items.Add(miLight);
            UpdateLightMenu();

            menu.Items.Add(new ToolStripSeparator());

            // 设置子菜单：开机自启 / 界面主题（黑·白）/ 运行日志 / 程序文件夹
            miSettings = new ToolStripMenuItem("设置");
            miAutoStart = new ToolStripMenuItem("开机自动启动");
            miAutoStart.Checked = Config.Current.AutoStart;
            miAutoStart.Click += delegate
            {
                Config.Current.AutoStart = !Config.Current.AutoStart;
                Installer.SetAutoStart(Config.Current.AutoStart);
                Config.Save();
                miAutoStart.Checked = Config.Current.AutoStart;
            };
            miSettings.DropDownItems.Add(miAutoStart);
            miSettings.DropDownItems.Add(new ToolStripSeparator());

            miThemeDark = new ToolStripMenuItem("深色界面（黑）");
            miThemeDark.Click += delegate { SetTheme("dark"); };
            miThemeLight = new ToolStripMenuItem("浅色界面（白）");
            miThemeLight.Click += delegate { SetTheme("light"); };
            miSettings.DropDownItems.Add(miThemeDark);
            miSettings.DropDownItems.Add(miThemeLight);
            miSettings.DropDownItems.Add(new ToolStripSeparator());

            miLog = new ToolStripMenuItem("查看运行日志");
            miLog.Click += delegate
            {
                try
                {
                    if (!File.Exists(Log.LogPath)) Log.Info("（日志为空）");
                    Process.Start("notepad.exe", "\"" + Log.LogPath + "\"");
                }
                catch { }
            };
            miSettings.DropDownItems.Add(miLog);

            miFolder = new ToolStripMenuItem("打开程序文件夹");
            miFolder.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + Installer.InstallDir + "\""); } catch { }
            };
            miSettings.DropDownItems.Add(miFolder);
            menu.Items.Add(miSettings);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Click += delegate { ExitApp(); };
            menu.Items.Add(miExit);

            UpdateThemeMenu();
            ApplyTheme();

            notify = new NotifyIcon();
            bool lightTray = IsLightTaskbar();
            trayIconKey = "gray|-1|" + (lightTray ? "1" : "0");
            trayIcon = MakeBatteryIcon("gray", -1, lightTray);
            notify.Icon = trayIcon;
            notify.Text = "DS5 触觉 · 启动中";
            notify.ContextMenuStrip = menu;
            notify.Visible = true;
            notify.DoubleClick += delegate { StartTest(); };

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 500;
            uiTimer.Tick += delegate { OnTick(); };
            uiTimer.Start();

            Log.Info("托盘启动 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " exe=" + Application.ExecutablePath);
            battery.Start();
            light = new LightKeeper(battery);
            light.Start();
            deviceNotify = new DeviceNotifyForm();
            deviceNotify.DeviceChanged += delegate { Log.Info("USB 插拔通知 -> 立即重写灯条"); LightControl.InvalidateTargetProbe(); light.Kick(); };
            ApplyHapticMode(false);
            lastTick = DateTime.MinValue;
            OnTick();
        }

        private void OnTick()
        {
            // 后台测试结果回到 UI 线程再弹气泡
            HapticTestResult r = pendingResult;
            if (r != null)
            {
                pendingResult = null;
                testing = false;
                miTest.Text = "测试原生触觉";
                miTest.Enabled = true;
                Balloon(r.Title, r.Detail, r.Pass ? ToolTipIcon.Info : ToolTipIcon.Warning, true);
            }

            if (pendingTriggerDone)
            {
                pendingTriggerDone = false;
                triggerTesting = false;
                miTriggerTest.Text = "测试自适应扳机";
                miTriggerTest.Enabled = true;
                if (pendingTriggerOk)
                    Balloon("自适应扳机测试完成", "R2 刚才是阻力、L2 是震动，现已自动松开。", ToolTipIcon.Info, true);
                else
                    Balloon("自适应扳机测试失败", pendingTriggerDetail, ToolTipIcon.Warning, true);
            }

            if (busyRefreshing) return;
            if ((DateTime.Now - lastTick).TotalMilliseconds < 2000) return;
            lastTick = DateTime.Now;
            RefreshState();
        }

        private void RefreshState()
        {
            busyRefreshing = true;
            try
            {
                string key; string tone; string status; string tip; string batteryText; string connectionText;
                ComputeState(out key, out tone, out status, out tip, out batteryText, out connectionText);

                // 只在值真的变了才改控件：改文字/图标会让整条主菜单重新布局，
                // 已弹出的子菜单跟着被挪位重画（就是之前连接手柄后子菜单定时闪一下的原因）。
                UpdateTrayIcon(tone, battery.Capacity, IsLightTaskbar());
                string tipText = tip.Length > 63 ? tip.Substring(0, 63) : tip;
                if (notify.Text != tipText) notify.Text = tipText;
                Bitmap dot = DotFor(tone);
                if (!ReferenceEquals(miStatus.Image, dot)) miStatus.Image = dot;
                if (miStatus.Text != status) miStatus.Text = status;
                if (miBattery.Text != batteryText) miBattery.Text = batteryText;
                if (miConnection.Text != connectionText) miConnection.Text = connectionText;
                if (miBattery.Text != lastBatteryText)
                {
                    lastBatteryText = miBattery.Text;
                    Log.Info("电量显示: " + lastBatteryText);
                }

                if (key != lastKey)
                {
                    Log.Info("状态 -> [" + key + "] " + status + " · " + connectionText);
                    if (key == "ready" || key == "ready_wired")
                    {
                        if (lastKey.Length > 0)
                        {
                            bool adaptive = Config.Current.HapticMode == HapticModes.Adaptive;
                            if (key == "ready_wired")
                                Balloon("有线模式已就绪", "手柄已通过 USB 有线连接，原生触觉直接可用。双击图标可自检。", ToolTipIcon.Info, false);
                            else if (adaptive)
                                Balloon("适配震动已就绪", "手柄已通过蓝牙连上，适配模式已开启：游戏声音会转成震动。", ToolTipIcon.Info, false);
                            else
                                Balloon("蓝牙模式已就绪", "手柄已通过蓝牙连上，进游戏直接玩。双击图标可自检。", ToolTipIcon.Info, false);
                        }
                    }
                    lastKey = key;
                }
            }
            catch (Exception ex)
            {
                Log.Info("刷新状态异常: " + ex.Message);
            }
            finally
            {
                busyRefreshing = false;
            }
        }

        private void ComputeState(out string key, out string tone, out string status, out string tip, out string batteryText, out string connectionText)
        {
            key = "unknown"; tone = "gray"; status = "启动中"; tip = "原生触觉 · 启动中";
            batteryText = "电量：手柄未连接";
            connectionText = "连接模式：未连接";

            var hidAll = DualSense.Enumerate();
            DsDevice wired = null;
            DsDevice virtualUsb = null;
            for (int i = 0; i < hidAll.Count; i++)
            {
                DsDevice d = hidAll[i];
                if (d.IsBluetooth) continue;
                if (d.IsVirtual)
                {
                    if (virtualUsb == null) virtualUsb = d;
                }
                else if (wired == null) wired = d;
            }

            bool adaptive = Config.Current.HapticMode == HapticModes.Adaptive;
            string word = adaptive ? "适配震动" : "原生触觉";

            // 真实 USB 有线优先：不依赖 vDS，插线也能直接原生触觉
            if (wired != null)
            {
                key = "ready_wired"; tone = "green";
                status = word;
                connectionText = "连接模式：有线";
                int cap = battery.Capacity;
                string sw = battery.StatusWord();
                if (cap >= 0)
                {
                    batteryText = "电量：" + cap + "%" + (sw.Length > 0 ? "（" + sw + "）" : "");
                    tip = word + " · 有线 " + cap + "%" + (sw.Length > 0 ? " " + sw : "");
                }
                else
                {
                    batteryText = "电量：读取中…";
                    tip = word + " · 有线";
                }
                return;
            }

            if (!Vds.IsInstalled)
            {
                key = "noinstall"; tone = "orange";
                status = "缺少 vDS 组件";
                tip = "原生触觉 · 缺少组件";
                return;
            }

            string svc = Vds.ServiceStatus();
            if (svc == "NotInstalled")
            {
                key = "nosvc"; tone = "orange";
                status = "vDS 未安装";
                tip = "原生触觉 · 未安装";
                return;
            }
            if (svc == "Stopped" || svc == "Unknown")
            {
                key = "svcstopped"; tone = "orange";
                status = "vDS 服务未运行";
                tip = "原生触觉 · 服务未运行";
                return;
            }

            // 服务在跑：看 vDS 虚拟 USB 手柄是否已经出现（出现 = 蓝牙模式完全就绪）
            if (virtualUsb != null)
            {
                int cap = battery.Capacity;
                string sw = battery.StatusWord();
                key = "ready"; tone = "green";
                status = word;
                connectionText = "连接模式：蓝牙";
                if (cap >= 0)
                {
                    batteryText = "电量：" + cap + "%" + (sw.Length > 0 ? "（" + sw + "）" : "");
                    tip = word + " · 蓝牙 " + cap + "%" + (sw.Length > 0 ? " " + sw : "");
                }
                else
                {
                    batteryText = "电量：读取中…";
                    tip = word + " · 蓝牙";
                }
                return;
            }

            // 虚拟手柄不在：若控制管道可访问，确认是否已注册过（一次性 attach；成功后 vdsd 持久化，开机自动建虚拟手柄）
            string detail = "";
            bool pipeOk = false;
            string addr = null;
            if (!pipeBlocked)
            {
                addr = Vds.EnsureRegistered(out detail, out pipeOk);
                if (!pipeOk && Vds.IsInstalled) pipeBlocked = true;
                if ((DateTime.Now - lastAttachTry).TotalSeconds > 8)
                {
                    lastAttachTry = DateTime.Now;
                    if (detail.Length > 0) Log.Info("[attach] " + detail);
                }
            }
            else
            {
                pipeOk = false;
            }

            if (!pipeOk)
            {
                // 普通权限连不上 vdsd 控制管道：注册信息已由 vDS 持久化，直接显示待机即可
                key = "waiting"; tone = "blue";
                status = "待机";
                tip = "原生触觉 · 待机";
                return;
            }

            if (addr == null)
            {
                key = "notarget"; tone = "gray";
                status = "等待手柄";
                tip = "原生触觉 · 等待手柄";
                return;
            }

            // 已注册但没有虚拟手柄：看物理手柄蓝牙在不在线
            bool anyOnline = false;
            var targets = Vds.ListTargets();
            for (int i = 0; i < targets.Count; i++) if (targets[i].Online) { anyOnline = true; break; }

            if (anyOnline)
            {
                key = "connecting"; tone = "blue";
                status = "连接中…";
                connectionText = "连接模式：蓝牙";
                tip = "原生触觉 · 连接中";
            }
            else
            {
                key = "waiting"; tone = "blue";
                status = "待机";
                tip = "原生触觉 · 待机";
            }
        }

        private void StartTest()
        {
            if (testing) return;
            if (!Vds.IsInstalled) { Balloon("还没装好", "缺少 vDS 虚拟手柄组件。", ToolTipIcon.Warning, true); return; }
            testing = true;
            miTest.Text = "测试中…";
            miTest.Enabled = false;
            Log.Info("=== 手动触觉自检开始 ===");
            Thread t = new Thread(delegate()
            {
                HapticTestResult r;
                try { r = HapticTest.Run(true); }
                catch (Exception ex)
                {
                    r = new HapticTestResult();
                    r.Pass = false; r.Title = "原生触觉测试出错"; r.Detail = ex.Message;
                    Log.Info("[haptictest] 异常: " + ex);
                }
                Log.Info("[haptictest] " + r.Title + " — " + r.Detail);
                Log.Info("=== 手动触觉自检结束 ===");
                pendingResult = r;
            });
            t.IsBackground = true;
            t.Start();
        }

        private void StartTriggerTest()
        {
            if (triggerTesting) return;
            if (!Vds.IsInstalled) { Balloon("还没装好", "缺少 vDS 虚拟手柄组件。", ToolTipIcon.Warning, true); return; }
            if (DualSense.FindUsb() == null) { Balloon("手柄未就绪", "虚拟手柄还没连上，等托盘变绿再试。", ToolTipIcon.Warning, true); return; }
            triggerTesting = true;
            miTriggerTest.Text = "自适应扳机测试中…";
            miTriggerTest.Enabled = false;
            Balloon("自适应扳机测试", "按住 R2 感受阻力、按住 L2 感受震动（5 秒后自动松开）。", ToolTipIcon.Info, true);
            Log.Info("=== 手动自适应扳机测试开始 ===");
            Thread t = new Thread(delegate()
            {
                string detail = "";
                bool ok;
                try { ok = TriggerTest.Run(5000, out detail); }
                catch (Exception ex)
                {
                    ok = false;
                    detail = ex.Message;
                    try { TriggerControl.SetEffects(TriggerControl.Off(), TriggerControl.Off(), out detail); } catch { }
                }
                Log.Info("[triggertest] " + (ok ? "OK" : "FAIL") + " — " + detail);
                Log.Info("=== 手动自适应扳机测试结束 ===");
                pendingTriggerDetail = detail;
                pendingTriggerOk = ok;
                pendingTriggerDone = true;
            });
            t.IsBackground = true;
            t.Start();
        }

        private void SetHapticMode(string mode)
        {
            mode = HapticModes.Normalize(mode);
            bool adaptiveWanted = mode == HapticModes.Adaptive;
            if (Config.Current.HapticMode != mode)
            {
                Config.Current.HapticMode = mode;
                Config.Save();
            }
            UpdateModeMenu();
            ApplyHapticMode(true);
            RefreshState();
            Log.Info("震动模式 -> " + (adaptiveWanted ? "适配（音频转震动）" : "原生（手柄触觉）"));
        }

        private void UpdateModeMenu()
        {
            bool adaptive = Config.Current.HapticMode == HapticModes.Adaptive;
            miModeNative.Checked = !adaptive;
            miModeAdaptive.Checked = adaptive;
        }

        private void ApplyHapticMode(bool announce)
        {
            bool want = Config.Current.HapticMode == HapticModes.Adaptive;
            lock (adaptiveGate)
            {
                if (want)
                {
                    if (adaptive == null)
                    {
                        adaptive = new AdaptiveHaptic();
                        adaptive.Start();
                        if (announce)
                            Balloon("适配模式已开启", "抓系统声音转成震动（只走 3/4 声音声道），适合没适配手柄的游戏；玩原生触觉游戏请切回原生模式。", ToolTipIcon.Info, true);
                    }
                }
                else
                {
                    if (adaptive != null)
                    {
                        try { adaptive.Stop(); } catch { }
                        adaptive = null;
                    }
                }
            }
        }

        private void Balloon(string title, string text, ToolTipIcon kind, bool force)
        {
            if (!force && (DateTime.Now - lastBalloon).TotalSeconds < 8) return;
            lastBalloon = DateTime.Now;
            try { notify.ShowBalloonTip(3200, title, text, kind); } catch { }
        }

        private void SetLightMode(string mode)
        {
            Config.Current.LightMode = mode;
            Config.Save();
            UpdateLightMenu();
            light.Kick();
            Log.Info("灯光模式 -> " + mode + "（" + LightControl.ModeWord(mode) + "）");
        }

        private void PickCustomColor()
        {
            using (ColorDialog dlg = new ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.AnyColor = true;
                dlg.SolidColorOnly = false;
                dlg.Color = ToColor(Config.Current.LightColor);
                if (dlg.ShowDialog() != DialogResult.OK) return;
                Config.Current.LightColor = dlg.Color.ToArgb() & 0xFFFFFF;
                Config.Current.LightMode = LightControl.ModeCustom;
                Config.Save();
                UpdateLightMenu();
                light.Kick();
                Log.Info("灯光模式 -> custom（自定义颜色 " + LightControl.Hex(Config.Current.LightColor) + "）");
            }
        }

        private void UpdateLightMenu()
        {
            string mode = Config.Current.LightMode;
            miLightGame.Checked = mode == LightControl.ModeGame;
            miLightBattery.Checked = mode == LightControl.ModeBattery;
            miLightBatteryPulse.Checked = mode == LightControl.ModeBatteryPulse;
            miLightCustom.Checked = mode == LightControl.ModeCustom;
            miLightCustomPulse.Checked = mode == LightControl.ModeCustomPulse;
            miLightRainbow.Checked = mode == LightControl.ModeRainbow;
            miLightOff.Checked = mode == LightControl.ModeOff;
            try
            {
                Image old1 = miLightCustom.Image;
                miLightCustom.Image = MakeSwatch(ToColor(Config.Current.LightColor));
                if (old1 != null) old1.Dispose();
                Image old2 = miLightCustomPulse.Image;
                miLightCustomPulse.Image = MakeSwatch(ToColor(Config.Current.LightColor));
                if (old2 != null) old2.Dispose();
            }
            catch { }
        }

        /// <summary>0xRRGGBB → 不透明 Color（Color.FromArgb(int) 会把最高字节当 Alpha，直接传会变全透明）。</summary>
        private static Color ToColor(int rgb)
        {
            return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }

        private static Image MakeSwatch(Color c)
        {
            Bitmap bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (System.Drawing.Drawing2D.GraphicsPath path = MenuGeometry.RoundedRect(new RectangleF(1f, 1f, 14f, 14f), 4f))
                {
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, path);
                    using (Pen p = new Pen(Color.FromArgb(150, 168, 188), 1f)) g.DrawPath(p, path);
                }
            }
            return bmp;
        }

        private void SetTheme(string theme)
        {
            Config.Current.UiTheme = theme;
            Config.Save();
            UpdateThemeMenu();
            ApplyTheme();
            Log.Info("界面主题 -> " + (theme == "dark" ? "深色（黑）" : "浅色（白）"));
        }

        private void UpdateThemeMenu()
        {
            miThemeDark.Checked = Config.Current.UiTheme == "dark";
            miThemeLight.Checked = Config.Current.UiTheme != "dark";
        }

        /// <summary>按 Config.Current.UiTheme 给主菜单和所有子菜单统一套上黑白配色渲染器。</summary>
        private void ApplyTheme()
        {
            try
            {
                MenuThemeRenderer r = new MenuThemeRenderer(MenuPalette.For(Config.Current.UiTheme));
                ToolStripManager.Renderer = r;
                ApplyStripTheme(menu, r);
                HookRounded(menu);
                foreach (ToolStripItem it in menu.Items) ApplyDropDownTheme(it, r);
                menu.Invalidate();
            }
            catch (Exception ex) { Log.Info("切换界面主题异常: " + ex.Message); }
        }

        private static void ApplyStripTheme(ToolStrip strip, MenuThemeRenderer r)
        {
            // 直接设置 Renderer 即可（RenderMode 由框架自动切换为 Custom，手动设 Custom 会抛异常）
            strip.Renderer = r;
            strip.BackColor = r.Palette.Back;
            strip.ForeColor = r.Palette.Fore;
        }

        private static void ApplyDropDownTheme(ToolStripItem item, MenuThemeRenderer r)
        {
            ToolStripDropDownItem dd = item as ToolStripDropDownItem;
            if (dd == null) return;
            ToolStripDropDown drop = dd.DropDown;
            ApplyStripTheme(drop, r);
            HookRounded(drop);
            foreach (ToolStripItem child in drop.Items) ApplyDropDownTheme(child, r);
        }

        /// <summary>下拉菜单每次弹出/尺寸变化时，把窗口裁成圆角矩形（只挂一次事件）。</summary>
        private static void HookRounded(ToolStripDropDown drop)
        {
            if ((drop.Tag as string) == "rounded") return;
            drop.Tag = "rounded";
            drop.Opened += delegate { MenuGeometry.ApplyRoundedRegion(drop, MenuThemeRenderer.CornerRadius); };
            drop.Resize += delegate { MenuGeometry.ApplyRoundedRegion(drop, MenuThemeRenderer.CornerRadius); };
        }

        private static Bitmap MakeDot(Color c)
        {
            Bitmap bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, 3, 3, 10, 10);
            }
            return bmp;
        }

        private Bitmap DotFor(string tone)
        {
            if (tone == "green") return dotGreen;
            if (tone == "blue") return dotBlue;
            if (tone == "orange") return dotOrange;
            return dotGray;
        }

        private void UpdateTrayIcon(string tone, int cap, bool lightTaskbar)
        {
            int shown = cap >= 0 ? Math.Min(100, cap) : -1;
            string k = tone + "|" + shown + "|" + (lightTaskbar ? "1" : "0");
            if (trayIcon != null && k == trayIconKey) return;
            Icon next = MakeBatteryIcon(tone, shown, lightTaskbar);
            Icon old = trayIcon;
            notify.Icon = next;
            trayIcon = next;
            trayIconKey = k;
            if (old != null) { try { old.Dispose(); } catch { } }
        }

        private static bool IsLightTaskbar()
        {
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme", 0);
                return v != null && Convert.ToInt32(v) != 0;
            }
            catch { return false; }
        }

        /// <summary>Apple 系统色：浅色/深色任务栏各一套，保证对比度。</summary>
        private static Color ToneColor(string tone, bool light)
        {
            if (tone == "green") return light ? Color.FromArgb(40, 205, 65) : Color.FromArgb(48, 209, 88);
            if (tone == "blue") return light ? Color.FromArgb(0, 122, 255) : Color.FromArgb(10, 132, 255);
            if (tone == "orange") return light ? Color.FromArgb(255, 149, 0) : Color.FromArgb(255, 159, 10);
            return light ? Color.FromArgb(142, 142, 147) : Color.FromArgb(152, 152, 157);
        }

        /// <summary>苹果风托盘图标：透明底，无边框；前面彩色状态点，后面大号电量数字。</summary>
        private static Icon MakeBatteryIcon(string tone, int cap, bool lightTaskbar)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    // 前：连接状态圆点（更大、贴近最左）
                    using (SolidBrush db = new SolidBrush(ToneColor(tone, lightTaskbar)))
                        g.FillEllipse(db, 0f, 12.3f, 7.4f, 7.4f);

                    // 后：电量数字，留出呼吸感；浅色任务栏用黑字，深色任务栏用白字
                    string text = cap >= 0 ? cap.ToString() : "--";
                    Color textColor = cap >= 0
                        ? (lightTaskbar ? Color.FromArgb(28, 28, 30) : Color.FromArgb(245, 245, 247))
                        : (lightTaskbar ? Color.FromArgb(110, 110, 115) : Color.FromArgb(165, 165, 170));
                    DrawTrayDigits(g, text, textColor, new RectangleF(10.8f, 1.0f, 21.2f, 30.0f));
                }
                IntPtr h = bmp.GetHicon();
                try { return (Icon)Icon.FromHandle(h).Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        /// <summary>用矢量路径把数字放大到目标区域（圆头粗体，接近苹果 SF Rounded 的圆润感）。</summary>
        private static void DrawTrayDigits(Graphics g, string text, Color color, RectangleF area)
        {
            string[] families = { "Arial Rounded MT Bold", "Segoe UI" };
            for (int i = 0; i < families.Length; i++)
            {
                try
                {
                    using (FontFamily ff = new FontFamily(families[i]))
                    using (System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath())
                    using (System.Drawing.Drawing2D.Matrix m = new System.Drawing.Drawing2D.Matrix())
                    {
                        int style = i == 0 ? (int)FontStyle.Regular : (int)FontStyle.Bold;
                        path.AddString(text, ff, style, 100f, new PointF(0f, 0f), StringFormat.GenericTypographic);
                        RectangleF b = path.GetBounds();
                        if (b.Width <= 0f || b.Height <= 0f) return;
                        float sx = area.Width / b.Width;
                        float sy = Math.Min(area.Height / b.Height, sx * 1.2f);
                        float w = b.Width * sx, h = b.Height * sy;
                        float x = area.X + (area.Width - w) / 2f;
                        float y = area.Y + (area.Height - h) / 2f;
                        m.Translate(x - b.X * sx, y - b.Y * sy);
                        m.Scale(sx, sy);
                        path.Transform(m);
                        using (SolidBrush br = new SolidBrush(color)) g.FillPath(br, path);
                        return;
                    }
                }
                catch { }
            }
        }

        /// <summary>隐藏窗口：接收 Windows 的 USB/HID 插拔通知，用来第一时间切换灯条目标并覆盖插线瞬间的红灯。</summary>
        private sealed class DeviceNotifyForm : Form
        {
            public event Action DeviceChanged;
            private IntPtr notifyHandle = IntPtr.Zero;

            public DeviceNotifyForm()
            {
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                Location = new Point(-32000, -32000);
                Width = 1;
                Height = 1;
                IntPtr h = Handle; // 不显示窗口，但必须创建句柄才能收设备通知
                try
                {
                    Guid hidGuid;
                    Native.HidD_GetHidGuid(out hidGuid);
                    Native.DEV_BROADCAST_DEVICEINTERFACE filter = new Native.DEV_BROADCAST_DEVICEINTERFACE();
                    filter.dbcc_size = Marshal.SizeOf(typeof(Native.DEV_BROADCAST_DEVICEINTERFACE));
                    filter.dbcc_devicetype = Native.DBT_DEVTYP_DEVICEINTERFACE;
                    filter.dbcc_classguid = hidGuid;
                    filter.dbcc_name = null;
                    notifyHandle = Native.RegisterDeviceNotificationW(h, ref filter, 0);
                    if (notifyHandle == IntPtr.Zero) Log.Info("USB 设备通知注册失败 " + Marshal.GetLastWin32Error());
                }
                catch { }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_DEVICECHANGE)
                {
                    long evt = m.WParam.ToInt64();
                    if (evt == Native.DBT_DEVICEARRIVAL || evt == Native.DBT_DEVICEREMOVECOMPLETE)
                    {
                        Action handler = DeviceChanged;
                        if (handler != null) { try { handler(); } catch { } }
                    }
                }
                base.WndProc(ref m);
            }

            protected override void Dispose(bool disposing)
            {
                if (notifyHandle != IntPtr.Zero)
                {
                    try { Native.UnregisterDeviceNotification(notifyHandle); } catch { }
                    notifyHandle = IntPtr.Zero;
                }
                base.Dispose(disposing);
            }
        }

        private void ExitApp()
        {
            try { uiTimer.Stop(); } catch { }
            try { light.Stop(); } catch { }
            try { deviceNotify.Dispose(); } catch { }
            try { battery.Stop(); } catch { }
            lock (adaptiveGate) { if (adaptive != null) { try { adaptive.Stop(); } catch { } adaptive = null; } }
            try { notify.Visible = false; notify.Dispose(); } catch { }
            try { Config.Save(); } catch { }
            ExitThread();
        }
    }
}