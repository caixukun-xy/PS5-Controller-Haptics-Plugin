# PS5 手柄触觉反馈适配插件

Windows 下让 PS5 DualSense 通过蓝牙使用原生触觉和自适应扳机，不用插线。

关键词：震动反馈、触觉反馈、原生3D震动反馈、PS5 手柄、DualSense、蓝牙无线、自适应扳机。

<p align="center">
  <img src="docs/screenshots/dark_main.png" width="300" alt="深色主题主菜单">
  <img src="docs/screenshots/light_main.png" width="300" alt="浅色主题主菜单">
</p>

**v8.2** · Windows 10 1903+ / Windows 11 x64 · 支持 DualSense、DualSense Edge（未实测）；不支持 PS4 DualShock 4、Xbox 手柄

## 功能

- 原生触觉：游戏直接写虚拟 DualSense 的 3/4 声道，默认模式
- 适配模式：抓取系统默认播放设备混音，提取 30~150Hz 低频冲击转为震动，给没有原生适配的游戏和视频用
- 低延迟：8 块预缓冲约 85ms；原生触觉短缺口保持，减少游戏音频提交不足时的断断续续
- 电量显示（圆润电量托盘图标，整十档）、连接模式显示（蓝牙 / 有线 / 未连接）、灯条控制与灯效、自适应扳机测试
- 深色/浅色圆角托盘菜单，开机自启

## 安装

1. 到 [Releases](../../releases) 下载 `DS5Haptics-v8.2-win64.zip`，完整解压（不要在压缩包里直接运行）
2. 手柄先配对蓝牙：关机时按住 PS 键 + 创建键约 3 秒，在 Windows「设置 → 蓝牙和设备」里配对
3. 双击 `一键安装.bat`，允许管理员权限，等待脚本完成
4. 手动重启电脑；重启后按 PS 键连接手柄，托盘显示「原生触觉」即可进游戏

安装需联网下载 USB/IP 和 HidHide（约 33 MB），首次安装后需重启一次。没检测到手柄时可按提示先配对，或之后运行 `添加手柄.bat`。SmartScreen 提示未签名时，点「更多信息 → 仍要运行」。

详细步骤和常见问题见 [使用说明.txt](使用说明.txt)。

## 使用

- 托盘绿色为就绪，蓝色为待机，橙色为服务异常，灰色为没找到配对过的手柄
- 右键托盘可切换震动模式、灯光，测试原生触觉和自适应扳机；双击图标 = 测试原生触觉
- 设置里可改开机自启、深色/浅色界面、查看运行日志

两种震动模式：

| 模式 | 做法 | 适合 |
| --- | --- | --- |
| 原生模式（默认） | 游戏直接写虚拟 DualSense 的 3/4 声道 | 支持 DualSense 原生触觉的游戏 |
| 适配模式 | 抓取系统默认播放设备混音，取 30~150Hz 低频冲击写入 3/4 声道 | 没有原生触觉的游戏、视频 |

适配模式是通用低频冲击感，不等同于原厂触觉；支持原生触觉的游戏建议切回原生模式。

## 常见问题

- **支持 PS4 手柄吗？** 不支持，DS4 没有 DualSense 的音圈致动器、原生触觉协议和自适应扳机。
- **插 USB 线能用吗？** 可以，有线时 Windows 直接走 USB 原生触觉，vDS 不工作。
- **游戏里没有原生触觉？** 检查 Steam：库右键游戏 → 属性 → 控制器 → 禁用 Steam 输入；再确认托盘是绿色「原生触觉」。
- **怎么卸载？** 运行 `一键卸载.bat`，或在 Windows「设置 → 应用」里卸载 DS5Haptics。

## 构建与许可

源码在 `src/`，运行 `powershell -ExecutionPolicy Bypass -File .\build.ps1` 构建，需要 Windows 自带的 .NET Framework 4.x `csc.exe`。

基于 [vDS](https://github.com/hurryman2212/vds)（MIT），安装时从官方 release 下载 usbip-win2 与 HidHide。本项目采用 MIT 许可，详见 [LICENSE](LICENSE) 和 [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt)。与 Sony Interactive Entertainment 无关联。