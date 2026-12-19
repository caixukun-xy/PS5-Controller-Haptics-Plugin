# DS5Haptics

**让 PS5 DualSense 在 Windows 上「只用蓝牙、不插线」也能享受索尼原厂同款原生触觉（HD 触觉）和自适应扳机。**

开机自启、零设置、自动识别手柄，右键托盘完成一切。基于开源的 [vDS](https://github.com/hurryman2212/vds) 虚拟有线 DualSense 方案。

<p align="center">
  <img src="docs/screenshots/dark_main.png" width="300" alt="深色主题主菜单">
  <img src="docs/screenshots/light_main.png" width="300" alt="浅色主题主菜单">
</p>

> **v8.0** · Windows 10 1903+ / Windows 11 x64 · 仅支持 **DualSense / DualSense Edge**（不支持 PS4 DualShock 4、Xbox 手柄）
>
> 玩家实测：蓝牙原生触觉延迟与手感几乎和插 USB 线一致。

---

## 它解决什么问题

Windows 上蓝牙连接 DualSense 时，不少游戏不会输出原生触觉和自适应扳机——因为索尼的原生触觉走的是 USB 4 声道音圈通路，蓝牙下 Windows 只把它当普通 HID 手柄。

DS5Haptics 的做法是：

1. 用 **vDS** 把蓝牙 DualSense 实时桥接成一个「虚拟有线 DualSense」（带 4 声道声卡的 USB 复合设备）；
2. 用 **HidHide** 隐藏真实的蓝牙 HID，避免游戏看到两只手柄；
3. 游戏以为手柄是插线的，于是照常把 3/4 声道触觉波形和 HID 输出报告（灯光、自适应扳机）发给虚拟手柄，由 vDS 经蓝牙转发给真手柄。

所以：**只有游戏发给音圈的触觉波形才会震**，人声、音乐、环境音不会让手柄乱震，手感是原厂逐场景调校的味道。

```text
支持 DualSense 的游戏
        │  3/4 声道触觉波形 + HID 输出报告
        ▼
虚拟有线 DualSense（vDS + usbip-win2 + HidHide）
        │  蓝牙 HID / Opus
        ▼
真实 DualSense：音圈致动器（原生触觉）+ 自适应扳机 + 灯光 + 电量回传
```

---

## 功能特性

| 功能 | 说明 |
| --- | --- |
| **原生触觉（原生模式）** | 游戏直接写虚拟手柄 3/4 声道，零处理、零额外合成，和插线同一条通路 |
| **适配模式** | 给没适配手柄的游戏/视频用：抓取系统默认播放设备的混音，提取 30~150Hz 低频冲击转为音圈震动（1/2 声道保持静音，不影响正常听声） |
| **低延迟补丁** | 自动给 `vdsd.exe` 打 1 字节补丁，预缓冲 24 → 8 块，首包等待约 240ms → 65~79ms |
| **电量显示** | 托盘菜单与悬停提示显示电量及充电状态（手柄原厂电池报告字节） |
| **灯光控制与灯效** | 跟随游戏 / 电量常亮 / 电量呼吸 / 自定义颜色 / 自定义呼吸 / 彩虹流光 / 关闭灯条 |
| **自适应扳机测试** | 一键体验：R2 阻力 + L2 震动，5 秒后自动松开（与微软 GameInput 编码一致） |
| **圆润黑白 UI** | 自绘圆角菜单，深色/浅色一键切换，微软雅黑 UI 10pt + DPI 感知，字迹清晰 |
| **省心安装** | 一键安装脚本自动装依赖、部署服务、打补丁、绑定手柄、设置开机自启；无需手动配置 |
| **一键卸载** | 卸载脚本自动清理托盘程序、自启、服务、驱动隐藏项；也会出现在「设置 → 应用」里 |

---

## 一键安装

### 安装前准备

- Windows 10 1903 或更高版本 / Windows 11，64 位
- 电脑有蓝牙，且手柄已和电脑完成过一次蓝牙配对
- 安装过程需要联网（自动从 GitHub 官方发布页下载 USB/IP 与 HidHide，约 33 MB）
- 首次安装需要**手动重启一次**电脑（USB/IP 与 HidHide 驱动要重启后才挂载）

### 安装步骤

1. 在 [Releases](../../releases) 下载最新的 `DS5Haptics-v8.0-win64.zip`，**完整解压**到任意文件夹（不要直接在压缩包里双击）；
2. 手柄先连一下蓝牙：关机状态下同时按住 **PS 键 + 创建键（Share）约 3 秒**，在 Windows「设置 → 蓝牙和设备」里配对 `DualSense Wireless Controller`；
3. 双击 **`一键安装.bat`**，在弹窗里点「是」授予管理员权限，等待脚本自动跑完；
   - 自动校验并安装 USB/IP、HidHide（SHA-256 + 数字签名）；
   - 自动部署 vDS 与低延迟补丁，注册开机自启的 `vdsd` 服务；
   - 自动安装托盘程序、写入默认配置、设置开机自启；
   - 自动绑定已配对的蓝牙 DualSense 到 vDS；
4. 看到「安装完成！还差最后一步：请手动重启电脑」后，**手动重启电脑**；
5. 重启后什么都不用设置：按手柄 PS 键连上蓝牙，约 1 秒后托盘图标变绿、右键显示「原生触觉」，直接进游戏即可。

> 如果安装脚本提示「还没有发现已配对的 DualSense」，按屏幕提示完成蓝牙配对后按回车继续；也可以之后再运行 `添加手柄.bat`。
>
> 如果 Windows SmartScreen 提示「Windows 已保护你的电脑」：本软件是开源脚本且未购买代码签名证书，点「更多信息 → 仍要运行」即可（所有脚本都在本仓库明文中，可自行审查）。

### 安装包内容

| 文件 | 用途 |
| --- | --- |
| `一键安装.bat` / `install.ps1` | 一键安装（自动提权、装依赖、打补丁、自启、绑手柄） |
| `一键卸载.bat` / `uninstall.ps1` | 一键卸载（清理托盘、自启、服务、vDS 与 HidHide 设备项） |
| `添加手柄.bat` / `add-controller.ps1` | 更换/新增 DualSense，或跳过绑定后手动补绑 |
| `files/` | 托盘程序 `DS5Haptics.exe`、vDS 组件（0.4.0-rc1）与图标 |
| `使用说明.txt` | 详细使用手册与常见问题 |
| `README.md` | 项目简介（你正在看的文件） |
| `src/`、`build.ps1` | 托盘程序源码与构建脚本（仅 GitHub 仓库内包含） |

---

## 使用说明

安装完成后托盘图标会一直待在任务栏右下角（小箭头里）：

- **绿色** = 已就绪（原生触觉通路工作正常）
- **蓝色** = 待机（手柄未开机 / 未连接蓝牙）
- **橙色** = 服务异常（重启电脑；仍不行看日志）
- **灰色** = 没找到配对过的手柄

**右键托盘图标**：

| 菜单项 | 作用 |
| --- | --- |
| 状态行 | 简约状态：`原生触觉` / `适配震动` / `待机` / `连接中…` / `等待手柄` / `vDS 服务未运行` |
| 电量行 | `电量：xx%（放电中 / 充电中 / 已充满）` |
| 重新检测连接 | 手柄没自动连接时手动刷新 |
| 测试原生触觉 | 向虚拟手柄 3/4 声道写一段触觉波形并读取加速度计，气泡提示「通过」即通路正常 |
| 测试自适应扳机 | R2 20% 后最大阻力、L2 持续震动，5 秒后自动松开 |
| **震动模式 ▸** | **原生模式**（默认，原厂触觉）/ **适配模式**（抓系统声音转震动，适合没适配手柄的游戏） |
| **灯光 ▸** | 跟随游戏 / 电量常亮 / 电量呼吸 / 自定义颜色… / 自定义呼吸 / 彩虹流光 / 关闭灯条 |
| **设置 ▸** | 开机自动启动 / 深色界面（黑）/ 浅色界面（白）/ 查看运行日志 / 打开程序文件夹 |
| 退出 | 退出托盘程序（下次开机仍会自启） |

双击托盘图标 = 测试原生触觉。

<p align="center">
  <img src="docs/screenshots/dark_settings.png" width="260" alt="设置子菜单">
  <img src="docs/screenshots/dark_light.png" width="260" alt="灯光子菜单">
  <img src="docs/screenshots/light_settings.png" width="260" alt="浅色主题设置子菜单">
</p>

### 两种震动模式怎么选

| 模式 | 原理 | 推荐场景 |
| --- | --- | --- |
| **原生模式**（默认） | 游戏直接写虚拟 DualSense 的 3/4 声道音圈波形，零额外延迟 | 《死亡搁浅 导演剪辑版》《对马岛之魂》《蜘蛛侠》系列、RE 引擎等支持 DualSense 原生触觉的游戏 |
| **适配模式** | WASAPI Loopback 抓取系统默认播放设备的混音 → 30~150Hz 带通 → 快/慢双包络 + 瞬态冲击门控 → 软饱和 → 写入 3/4 声道 | 没有原生触觉适配的游戏、看视频；抓不到时检查游戏是否输出到「默认播放设备」 |

适配模式的震动来自音频合成，手感是「低音炮 / 震动座椅」式的通用冲击感，不等同于原厂逐场景调校；玩原生适配游戏时切回**原生模式**手感最好。

### 电量与灯效说明

- 电量读的是手柄输入报告里的原厂电池字节（与索尼固件、Linux 官方驱动同一字节），电量按档位换算（5% 粒度），充电中 / 已充满状态会同步显示；读数刷新可能有延迟，属手柄上报机制。
- 电量灯光配色：绿 ≥80% ｜ 黄绿 60~70% ｜ 黄 40~50% ｜ 橙 20~30% ｜ 红 ≤10% ｜ 充电中 = 蓝 ｜ 已充满 = 绿。
- 动效常开时 vDS 日志（`C:\ProgramData\vDS\vdsd.log`）约多 4MB/小时（vDS 不会自动轮转），不玩灯效时切回「电量常亮」即可。

---

## 常见问题（FAQ）

**Q：为什么安装完必须重启一次？**
USB/IP 的虚拟 USB 主控驱动和 HidHide 过滤驱动首次安装后需要重启才会挂载。之后无需再重启；以后升级只需重新运行一键安装脚本。

**Q：支持 PS4 手柄（DualShock 4 / DS4）吗？**
**不支持。** 本软件只支持 PS5 DualSense（含 DualSense Edge，未实测）。原因：DS4 没有 DualSense 的音圈致动器、原生触觉协议和自适应扳机，vDS 也只虚拟 DualSense；DS4 在 Windows 上只能使用普通的偏心马达震动（Rumble），无法通过本方案获得原生触觉。

**Q：支持有线连接吗？**
支持。插 USB 线时 Windows 直接走 USB 原生触觉，vDS 不工作，无需额外设置。

**Q：进游戏没有原生触觉？**
先检查 Steam：`Steam → 库右键游戏 → 属性 → 控制器 → 禁用 Steam 输入`（Steam Input 会接管 PS5 手柄并屏蔽原生触觉）。再检查托盘状态是否为绿色「原生触觉」，以及手柄是否连在蓝牙上。

**Q：适配模式抓不到声音？**
它只监听 Windows「默认播放设备」的混音。如果游戏/耳机不是默认设备，请把输出切到默认设备，或改用原生模式。

**Q：电量百分比为什么偶尔不动？**
手柄只按自身节奏更新电池报告，Windows 端每 2 秒读取一次；电量变化不大或手柄未回传新报告时读数保持不变是正常的。

**Q：怎么卸载？**
运行安装包里的 `一键卸载.bat`（或 Windows「设置 → 应用 → 已安装的应用 → DS5Haptics」）。卸载会移除托盘程序、自启、`vdsd` 服务、vDS 文件与 HidHide 中的 DualSense 隐藏项；USB/IP 与 HidHide 驱动会保留，可在「设置 → 应用」里单独卸载。

**Q：安装脚本安全吗？**
全部源码都在本仓库中，明文可审查：安装脚本只做几件事——从 GitHub 官方 release 下载并校验 USB/IP 与 HidHide、部署 vDS、打 1 字节低延迟补丁、写开机自启、调用 `vdsctl attach` 绑定手柄；不会上传任何数据。

---

## 文件位置

| 路径 | 内容 |
| --- | --- |
| `%LOCALAPPDATA%\DS5Haptics\DS5Haptics.exe` | 托盘程序 |
| `%LOCALAPPDATA%\DS5Haptics\config.ini` | 托盘配置（灯光、主题、震动模式、自启） |
| `%LOCALAPPDATA%\DS5Haptics\DS5Haptics.log` | 托盘运行日志 |
| `C:\Program Files\vDS\` | vDS 守护进程 `vdsd.exe`、`vdsctl.exe`、`opus.dll` 及原版备份 `vdsd.exe.orig` |
| `C:\ProgramData\vDS\vdsd.db` | 已绑定的手柄地址与配置 |
| `C:\ProgramData\vDS\vdsd.log` | vDS 日志（无自动轮转） |
| `C:\ProgramData\DS5Haptics\install.log` | 一键安装日志 |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` | 开机自启项 `DS5BluetoothHaptics` |

---

## 项目结构

```text
DS5Haptics/
├─ 一键安装.bat / install.ps1      # 一键安装
├─ 一键卸载.bat / uninstall.ps1    # 一键卸载
├─ 添加手柄.bat / add-controller.ps1
├─ files/                          # 安装包运行时文件（exe / vDS 组件）
├─ src/                            # 托盘程序 C# 源码（.NET Framework 4.x）
│  ├─ DualSense.cs / Vds.cs / Battery.cs / LightControl.cs / TriggerControl.cs
│  ├─ HapticTest.cs / WasapiRender.cs / AdaptiveHaptic.cs
│  ├─ TrayApp.cs / MenuTheme.cs / Native.cs / Program.cs
├─ build.ps1                       # 用 Windows 自带 csc 编译
├─ docs/screenshots/               # 界面截图
└─ LICENSE / THIRD_PARTY_NOTICES.txt
```

### 从源码构建

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

需要 Windows 自带的 .NET Framework 4.x `csc.exe`（无需安装 Visual Studio）。构建产物为 `DS5Haptics.exe`。

---

## 致谢与许可

- [vDS](https://github.com/hurryman2212/vds)（MIT）—— 虚拟有线 DualSense 桥接核心（`vdsd.exe`、`vdsctl.exe`、`opus.dll`）
- [usbip-win2](https://github.com/vadimgrn/usbip-win2) —— Windows USB/IP 虚拟总线驱动（安装时从官方 release 下载）
- [HidHide](https://github.com/nefarius/HidHide) —— HID 设备隐藏过滤驱动（安装时从官方 release 下载）
- [Microsoft GameInput DualSenseHelper](https://github.com/microsoftconnect/GameInput) —— 自适应扳机 HID 报告编码参考
- 本项目源码采用 MIT 许可，详见 [LICENSE](LICENSE) 与 [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt)

> 本项目与 Sony Interactive Entertainment 无关联；PlayStation、DualSense 为其各自权利人的商标。