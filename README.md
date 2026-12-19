# PS5 手柄触觉反馈适配插件

Windows 下让 PS5 DualSense 通过蓝牙使用原生触觉和自适应扳机，不用插线。

关键词：震动反馈、触觉反馈、原生3D震动反馈、PS5 手柄、DualSense、蓝牙无线、自适应扳机。

程序开机自启、托盘常驻，自动连接已配对的手柄。底层基于开源的 [vDS](https://github.com/hurryman2212/vds) 虚拟有线 DualSense 方案。

<p align="center">
  <img src="docs/screenshots/dark_main.png" width="300" alt="深色主题主菜单">
  <img src="docs/screenshots/light_main.png" width="300" alt="浅色主题主菜单">
</p>

**v8.0** · Windows 10 1903+ / Windows 11 x64 · 支持 DualSense、DualSense Edge（未实测）；不支持 PS4 DualShock 4、Xbox 手柄

蓝牙模式下的延迟和手感接近 USB 有线。

## 原理

Windows 通过蓝牙连接 DualSense 时，很多游戏不会启用原生触觉和自适应扳机。这部分功能走的是 USB 的 4 声道音圈通路，蓝牙下系统只把 DualSense 当成普通 HID 手柄。

这个项目的做法：

1. 用 vDS 把蓝牙 DualSense 桥接成虚拟有线 DualSense（带 4 声道声卡的 USB 复合设备）。
2. 用 HidHide 隐藏真实的蓝牙 HID，避免游戏识别到第二个手柄。
3. 游戏按有线手柄的路径，把 3/4 声道触觉波形和 HID 输出报告（灯光、自适应扳机）发给虚拟手柄，vDS 再通过蓝牙转发给真手柄。

原生模式下，只有游戏发给音圈的触觉波形会驱动手柄，人声、音乐、环境音不会触发震动。

```text
支持 DualSense 的游戏
  -> 3/4 声道触觉 + HID 输出报告
虚拟有线 DualSense（vDS + usbip-win2 + HidHide）
  -> 蓝牙 HID / Opus
真实 DualSense：音圈致动器、自适应扳机、灯光、电量
```

## 功能

| 功能 | 说明 |
| --- | --- |
| 原生触觉（默认） | 游戏直接写虚拟手柄的 3/4 声道，不做额外处理 |
| 适配模式 | 给没有原生触觉的游戏或视频用。抓取系统默认播放设备的混音，提取 30~150Hz 低频冲击写入 3/4 声道；1/2 声道不变，不影响正常听声 |
| 低延迟补丁 | 安装时给 `vdsd.exe` 打 1 字节补丁，预缓冲 24 → 8 块，首包等待约 240ms → 65~79ms |
| 电量显示 | 托盘菜单和悬停提示显示电量、充电状态 |
| 灯光控制 | 跟随游戏 / 电量常亮 / 电量呼吸 / 自定义颜色 / 自定义呼吸 / 彩虹流光 / 关闭灯条 |
| 自适应扳机测试 | 一键测试 R2 阻力和 L2 震动，5 秒后自动松开 |
| 界面 | 圆角托盘菜单，深色/浅色切换；开机自启、日志等收在设置里 |
| 安装与卸载 | 一键安装依赖、服务、补丁、自启并绑定手柄；支持在 Windows「设置 → 应用」中卸载 |

## 安装

### 准备

- Windows 10 1903 或更高版本 / Windows 11，64 位
- 电脑有蓝牙，手柄已经和这台电脑完成过蓝牙配对
- 安装过程需要联网，脚本会下载 USB/IP 与 HidHide 官方安装包，约 33 MB
- 首次安装后需要手动重启一次电脑，USB/IP 和 HidHide 驱动重启后才会挂载

### 步骤

1. 到 [Releases](../../releases) 下载最新的 `DS5Haptics-v8.0-win64.zip`，完整解压到任意文件夹（不要在压缩包里直接运行）。
2. 手柄进入配对模式：关机状态下同时按住 **PS 键 + 创建键（Share）约 3 秒**，在 Windows「设置 → 蓝牙和设备」里配对 `DualSense Wireless Controller`。
3. 双击 `一键安装.bat`，弹窗里点「是」授予管理员权限，等待脚本跑完。脚本会校验并安装 USB/IP、HidHide，部署 vDS 和低延迟补丁，安装托盘程序并设置开机自启，最后绑定已配对的蓝牙手柄。
4. 看到完成提示后，手动重启电脑。
5. 重启后按 PS 键连接手柄。托盘图标变绿，右键菜单第一行显示「原生触觉」即可进游戏。

安装时没有检测到已配对的 DualSense，可以按提示先配对再继续，也可以稍后运行 `添加手柄.bat`。

如果 Windows SmartScreen 提示未签名，点「更多信息 → 仍要运行」。本项目没有购买代码签名证书，脚本和源码都在仓库里。

## 使用

托盘图标会显示在任务栏右下角：

- 绿色：已就绪
- 蓝色：待机（手柄未开机或未连接蓝牙）
- 橙色：服务异常（重启电脑，仍不行看日志）
- 灰色：没有找到配对过的手柄

右键菜单：

| 菜单项 | 作用 |
| --- | --- |
| 状态行 | 显示 `原生触觉` / `适配震动` / `待机` / `连接中…` / `等待手柄` / `vDS 服务未运行` |
| 电量行 | 显示电量和充电状态 |
| 重新检测连接 | 手柄没有自动连接时手动刷新 |
| 测试原生触觉 | 向虚拟手柄 3/4 声道写一段测试波形并读取加速度计，提示「通过」即通路正常 |
| 测试自适应扳机 | R2 阻力 + L2 震动，5 秒后自动松开（与 Microsoft GameInput 编码一致） |
| 震动模式 | 切换原生模式 / 适配模式 |
| 灯光 | 切换灯效和颜色 |
| 设置 | 开机自动启动、深色/浅色界面、查看运行日志、打开程序文件夹 |
| 退出 | 关闭托盘程序（下次开机仍会自启） |

双击托盘图标 = 测试原生触觉。

<p align="center">
  <img src="docs/screenshots/dark_settings.png" width="260" alt="设置子菜单">
  <img src="docs/screenshots/dark_light.png" width="260" alt="灯光子菜单">
  <img src="docs/screenshots/light_settings.png" width="260" alt="浅色主题设置子菜单">
</p>

### 两种震动模式

| 模式 | 做法 | 适合 |
| --- | --- | --- |
| 原生模式（默认） | 游戏直接写虚拟 DualSense 的 3/4 声道，无额外处理 | 支持 DualSense 原生触觉的游戏，比如《死亡搁浅 导演剪辑版》《对马岛之魂》《蜘蛛侠》系列、RE 引擎游戏 |
| 适配模式 | WASAPI Loopback 抓取系统默认播放设备的混音 → 30~150Hz 带通 → 快/慢双包络 + 瞬态冲击门控 → 软饱和 → 写入 3/4 声道 | 没有原生触觉的游戏、看视频；游戏需要输出到默认播放设备 |

适配模式震动来自音频合成，是类似低音炮或震动座椅的通用冲击感，不等同于原厂触觉。玩支持原生触觉的游戏时建议切回原生模式。

### 电量与灯效

- 电量读的是手柄输入报告里的原厂电池字节，按 5% 档位换算；充电中、已充满状态会同步显示。读数刷新可能有延迟，属于手柄上报机制。
- 电量灯色：绿 ≥80%｜黄绿 60~70%｜黄 40~50%｜橙 20~30%｜红 ≤10%；充电中为蓝色，已充满为绿色。
- 常开灯效会让 vDS 日志（`C:\ProgramData\vDS\vdsd.log`）每小时多约 4MB，vDS 不会自动轮转日志。不玩灯效时切回「电量常亮」即可（约 0.15MB/小时）。

## 常见问题

**第一次安装为什么要重启？**
USB/IP 的虚拟 USB 主控驱动和 HidHide 过滤驱动首次安装后需要重启才会挂载。之后不用再重启，升级时重新运行一键安装脚本即可。

**支持 PS4 手柄（DualShock 4）吗？**
不支持。DS4 没有 DualSense 的音圈致动器、原生触觉协议和自适应扳机，vDS 也只虚拟 DualSense。DS4 在 Windows 上只能使用普通的偏心马达震动。

**插 USB 线可以用吗？**
可以。插线时 Windows 直接走 USB 原生触觉，vDS 不工作，不需要额外设置。

**进游戏没有原生触觉？**
先检查 Steam：`Steam → 库右键游戏 → 属性 → 控制器 → 禁用 Steam 输入`。再确认托盘状态是绿色「原生触觉」，手柄连接在蓝牙上。

**适配模式抓不到声音？**
它只监听 Windows 默认播放设备的混音。如果游戏或耳机不是默认设备，把输出切到默认设备。

**电量百分比偶尔不动？**
手柄按自己的节奏更新电池报告，Windows 端每 2 秒读取一次。电量变化不大或手柄没有回传新报告时，读数保持不变是正常的。

**怎么卸载？**
运行安装包里的 `一键卸载.bat`，或在 Windows「设置 → 应用 → 已安装的应用」里卸载 DS5Haptics。卸载会移除托盘程序、自启、`vdsd` 服务、vDS 文件和 HidHide 中的 DualSense 隐藏项；USB/IP 与 HidHide 驱动会保留，可在设置里单独卸载。

**安装脚本安全吗？**
源码和脚本都在本仓库中，可以直接查看。安装脚本只从 GitHub 官方发布页下载并校验 USB/IP 与 HidHide、部署 vDS、打 1 字节低延迟补丁、写开机自启、调用 `vdsctl attach` 绑定手柄，不会上传数据。

## 文件位置

| 路径 | 内容 |
| --- | --- |
| `%LOCALAPPDATA%\DS5Haptics\` | 托盘程序 `DS5Haptics.exe`、配置 `config.ini`、日志 `DS5Haptics.log` |
| `C:\Program Files\vDS\` | `vdsd.exe`、`vdsctl.exe`、`opus.dll`、原版备份 `vdsd.exe.orig` |
| `C:\ProgramData\vDS\` | 手柄绑定配置 `vdsd.db`、vDS 日志 `vdsd.log` |
| `C:\ProgramData\DS5Haptics\install.log` | 一键安装日志 |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` | 开机自启项 `DS5BluetoothHaptics` |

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

需要 Windows 自带的 .NET Framework 4.x `csc.exe`，不用安装 Visual Studio。构建产物为 `DS5Haptics.exe`。

## 致谢与许可

- [vDS](https://github.com/hurryman2212/vds)（MIT）：虚拟有线 DualSense 桥接核心（`vdsd.exe`、`vdsctl.exe`、`opus.dll`）
- [usbip-win2](https://github.com/vadimgrn/usbip-win2)：Windows USB/IP 虚拟总线驱动，安装时从官方 release 下载
- [HidHide](https://github.com/nefarius/HidHide)：HID 设备隐藏过滤驱动，安装时从官方 release 下载
- [Microsoft GameInput DualSenseHelper](https://github.com/microsoftconnect/GameInput)：自适应扳机 HID 报告编码参考
- 本项目源码采用 MIT 许可，详见 [LICENSE](LICENSE) 与 [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt)

本项目与 Sony Interactive Entertainment 无关联；PlayStation、DualSense 为各自权利人的商标。