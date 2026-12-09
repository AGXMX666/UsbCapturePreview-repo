# UsbCapturePreview · USB 采集卡预览工具

一个给 USB 采集卡 / UVC 摄像头用的 Windows 预览程序。DirectShow 起图，Media Foundation 兜底，纯 C# + WinForms，无第三方依赖。

A lightweight Windows preview tool for USB capture cards and UVC cameras, built with C# and WinForms on DirectShow / Media Foundation. No third-party packages.

![平台](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)
![运行时](https://img.shields.io/badge/.NET-8.0-512BD4)
![语言](https://img.shields.io/badge/C%23-WinForms-239120)
![许可证](https://img.shields.io/badge/license-MIT-green)

![主界面](docs/screenshot.png)

<sub>采集卡 HDMI 输入本机桌面，1920 × 1080、60 fps、MJPG；右下角状态栏显示实时分辨率、帧率、像素格式和音频电平。</sub>

## 目录

- [特性](#特性)
- [界面与控件](#界面与控件)
- [快速开始](#快速开始)
- [延迟与性能](#延迟与性能)
- [工作原理](#工作原理)
- [目录结构](#目录结构)
- [常见问题](#常见问题)
- [调试参数](#调试参数)
- [已知限制](#已知限制)
- [更新日志](#更新日志)
- [许可证](#许可证)

## 特性

**画面**

- 设备下拉选择，热插拔自动重新枚举
- 分辨率 / 帧率 / 像素格式从设备能力枚举，可选"设备默认"或"自定义"
- 支持 MJPG、YUY2、UYVY、YVYU、NV12、I420、YV12、RGB24、RGB32、RGB565、RGB555
- 色彩空间（BT.601 / BT.709）与色彩范围（全部 / 有限）在软件转换时生效
- 垂直翻转、按摄像机旋转数据自动旋转（读 Media Foundation 的 `MF_MT_VIDEO_ROTATION`）
- 全屏：双击画面、`F11`、或画面右下角按钮进入，`Esc` / 双击退出，进入时短暂提示
- 等比缩放 + 黑边，不做拉伸；全屏 1:1 时走无缩放快路径

**延迟相关**

- 收到帧立刻上屏，不走定时器轮询
- 渲染锁只在换帧时短暂持有，绘制期间不阻塞解码线程
- 缓冲可选 禁用 / 自动 / 手动（20–240ms）
- 可选"低延迟绘制"：缩放时用最近邻代替双线性

**音频**

- 音频输出模式：禁用 / 采集音频 / 只采集音频
- 可选"播放采集的声音"（监听），从系统默认播放设备出声
- 状态栏实时电平条
- 采集、播放、设备开关全部在独立线程，界面线程不碰驱动

**设备与状态**

- 拔出设备立即停图并提示"设备已断开"，重新插入自动恢复
- 3 秒无帧兜底检测（驱动不上报拔插时也能发现）
- 拖出 USB 时不会停在最后一帧

**其它**

- 配置视频 / 配置 Crossbar：调出驱动自带的属性页
- 当不显示时禁用：最小化自动关闭采集，恢复窗口时重开
- 参数改动 0.5 秒防抖写盘，下次启动自动恢复
- 深色自绘控件，无系统控件拼凑感

### 全屏

![全屏](docs/fullscreen.png)

<sub>全屏 1:1 预览：双击画面、`F11` 或右下角按钮进入，`Esc` 退出。</sub>

## 界面与控件

| 控件 | 说明 |
|---|---|
| 设备 | 视频输入设备列表，插拔后自动刷新 |
| 取消激活 / 激活 | 停图并释放设备；再点重新打开 |
| 配置视频 | 设备属性页（亮度、对比度、曝光等，取决于驱动） |
| 配置 Crossbar | 模拟采集卡的输入源切换；UVC 采集卡没有该功能时会置灰 |
| 当不显示时禁用 | 窗口最小化时自动停图 |
| 分辨率/帧率类型 | 设备默认 / 自定义 |
| 分辨率、帧率、视频格式 | 自定义模式下从设备能力里选 |
| 色彩空间、色彩范围 | BT.601 / BT.709，全部 / 有限 |
| 缓冲 | 禁用 / 自动 / 手动（毫秒） |
| 垂直翻转、低延迟绘制 | 画面变换与绘制策略 |
| 应用摄像机旋转数据 | 按 `MF_MT_VIDEO_ROTATION` 旋转 |
| 优先使用硬件解码 | MJPG 时优先让采集卡直接输出 RGB，少解一次 JPEG |
| 音频输出模式 | 禁用音频 / 采集音频 / 只采集音频 |
| 播放采集的声音 | 监听回放 |
| 使用自定义的音频设备、音频设备 | 指定采音设备，默认按采集卡名称匹配 |

## 快速开始

**环境**

- Windows 10 / 11 x64
- [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0)（仅运行）
- .NET 8 SDK（编译）

**直接运行**

从 Releases 下载 `UsbCapturePreview-1.2.1.zip`，解压到任意普通目录，双击 `UsbCapturePreview.exe`。同目录的 `dll`、`*.runtimeconfig.json`、`*.deps.json` 不能少。

**从源码编译**

```powershell
git clone <repo-url>
cd UsbCapturePreview
dotnet build -c Release
bin\Release\net8.0-windows\UsbCapturePreview.exe
```

打包成绿色版目录：

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o dist
```

> 注意：程序所在的目录如果被沙箱或策略管控（某些开发工具的工作区、虚拟机共享目录），进程会被系统拒绝访问摄像头设备，表现为 `0x80070005`。把 `dist` 复制到 `C:\Tools`、桌面之类普通目录再运行即可。

## 延迟与性能

实测环境：Windows 11、1080p60 MJPG 采集卡、窗口 1240×812（预览区 1536×951）。

| 环节 | 耗时 |
|---|---|
| JPEG 解码（MJPG，1080p） | 5–7 ms |
| YUV 转 BGRA（YUY2，分块并行） | 5–8 ms |
| 绘制：全屏 1:1 | 5 ms |
| 绘制：窗口缩放，双线性 | 9 ms |
| 绘制：窗口缩放，低延迟绘制 | 6 ms |
| 采集回调 → 开始绘制 | < 1 ms |

程序自身增加的部分约 10–15 ms。剩下的是采集卡 USB 传输与内部缓冲、桌面窗口合成（DWM 固定约一帧）、显示器响应，不在程序控制范围内。

`--perf` 会在状态栏实时显示 `decode / paint / pipe` 三个数值。

## 工作原理

```
USB 采集卡
   │  UVC / MJPG
   ▼
DirectShow 采集过滤器 ──► SampleGrabber ──► Null Renderer
   │  （原始帧，回调进入托管代码）
   ▼
帧解码：MJPG→JPEG、YUY2/NV12/I420→BGRA（并行分块，可切 BT.601/709、全/有限范围）
   │
   ▼
双缓冲：解码写背缓冲 → 原子交换 → 立刻 Invalidate
   │
   ▼
绘制：等比适配、翻转/旋转、全屏 1:1 快路径
```

几条踩坑记录，写在这里省得别人再踩：

1. **不要用 `ICaptureGraphBuilder2::FindInterface`**。在某些驱动组合下它会直接让进程 `AccessViolation`。Crossbar 改成沿源过滤器输入引脚往上游找 `IAMCrossbar`。
2. **不要用 `IMediaControl::Run`**。本机实测调用即崩，改成对每个过滤器单独 `Run(0)`（Null Renderer → Grabber → Source），停止同理。
3. **设备能力枚举会失败**。如果设备正被自己占用，`IAMStreamConfig::GetStreamCaps` 拿不到能力，所以枚举只用于刷新列表，不用它决定采集通道。
4. **DirectShow → Media Foundation 的降级不能是永久的**。一次失败（比如切到缺驱动的虚拟摄像头）如果永久降级，切回来就再也开不了，所以每次启动都重新按顺序尝试。
5. **音频设备调用不能放在界面线程**。`waveInClose` 在驱动异常时会一直阻塞，界面跟着假死。全部挪到独立线程，停止只等 1.5 秒就放弃。
6. **按钮的 Click 别手动触发**。自定义控件里既手动 `OnClick` 又让基类在 `WM_LBUTTONUP` 触发，一次点击会执行两遍，表现为"按钮点了没反应"（开关类控件尤其明显）。

细节：

- **格式**：`IAMStreamConfig::GetStreamCaps` 给出的每个能力项包含完整 `AM_MEDIA_TYPE`，设置格式时把整块格式数据（`VIDEOINFOHEADER`）原样传回，避免自己拼结构体出错。
- **渲染**：3 张 32bpp 位图轮转，绘制时增加引用计数、旧帧绘制结束才回收，解码线程不会等绘制。
- **音频**：waveIn 采集 + waveOut 监听，48kHz / 16bit / 立体声，1 秒环形缓冲，欠载补静音。
- **Media Foundation 兜底**：Source Reader 直接读原始帧，格式仍走同一套解码器。
- **设置**：`%APPDATA%\UsbCapturePreview\settings.json`，界面改动 0.5 秒后写盘。

## 目录结构

```
UsbCapturePreview/
├─ DirectShow/            DirectShow 互操作与采集图
│  ├─ DsInterop.cs        COM 接口、结构体、GUID
│  ├─ DsDevices.cs        设备枚举、格式能力
│  ├─ DsFormat.cs         媒体类型解析
│  └─ CaptureController.cs 建图、格式设置、属性页
├─ Media/
│  ├─ VideoRenderer.cs    帧解码、双缓冲、旋转翻转
│  ├─ MfCapture.cs        Media Foundation 通道
│  └─ MfInterop.cs        MF COM 接口
├─ Audio/
│  └─ AudioMonitor.cs     waveIn 采集 + waveOut 监听
├─ UI/
│  ├─ Theme.cs            配色与字体
│  ├─ Controls.cs         自绘下拉框、按钮、复选框
│  ├─ VideoSurface.cs     预览画布、全屏、快路径绘制
│  ├─ SettingsPanel.cs    右侧参数面板
│  └─ MainForm.cs         窗口、状态栏、设备热插拔、参数持久化
├─ Engine/
│  └─ CaptureHost.cs      两套通道的统一入口
├─ Demo/
│  └─ SyntheticSource.cs  内置测试图源（--demo）
├─ docs/                  截图
├─ Program.cs             入口与命令行参数
└─ SelfTest.cs            无界面自检
```

## 常见问题

**预览里是采集卡自己的 "No Signal"**

这张图是采集卡输出的，说明 HDMI 输入侧没有信号。检查信号源是否开机、线是否插在 IN 口、输入分辨率是否被卡支持。

**提示"设备无法打开：可能被安全软件拦截，或被其他程序占用"**

按顺序排查：

1. 关掉正在占用设备的程序（OBS、浏览器、会议软件、相机应用）。
2. 安全软件的摄像头防护会按进程放行，仅关主界面或托盘不一定解除，需要在防护设置里把 exe 加白名单。
3. 程序所在目录被策略管控时也会被拒（见上文"从源码编译"的注意事项）。
4. 设备管理器里出现"未知 USB 设备（设备描述符请求失败）"说明 USB 链路本身有问题，换口或换线。

**采集了声音但听不到**

1. 确认「音频输出模式」不是「禁用音频」，并勾上「播放采集的声音」。
2. 声音走系统默认播放设备，检查任务栏音量和输出设备。
3. 安全软件的隐私/麦克风保护可能拦了新程序，需要在弹窗里点允许。
4. 看状态栏右下角的电平条：不动说明输入侧没声音。

**剪切设备后点"激活"没反应**

切换设备时程序会自动换图；如果你之前手动停用过，切换后保持停止，点「激活」才会开始。1.2.1 起这个状态是可预期的。

**帧率偏低**

1080p MJPG 是程序自己解 JPEG，占用一个核的 20%–30%。机器较慢时可在"分辨率/帧率类型"里选自定义，降到 30 fps 或 720p。

## 调试参数

```
UsbCapturePreview.exe --selftest <目录>   # 枚举设备与格式，抓 2 秒帧落 PNG 和 selftest.txt
UsbCapturePreview.exe --perf              # 状态栏显示解码/绘制/管线耗时
UsbCapturePreview.exe --demo              # 内置测试图源，无设备时验证渲染
UsbCapturePreview.exe --demo --perf       # 测试图源 + 耗时
UsbCapturePreview.exe --paint-fast        # 强制低延迟绘制
UsbCapturePreview.exe --sim-lost 8        # 8 秒后模拟设备断开
```

启动异常会写到 `%LOCALAPPDATA%\UsbCapturePreview\capture.log`。

## 已知限制

- 只做预览：不录制、不推流、不做 A/V 同步。
- 单设备：同一时间只预览一个采集设备。
- MJPG 是软件解码，1080p60 下单核占用较高。
- Media Foundation 通道没有 DirectShow 的属性页与 Crossbar。
- 延迟受限于 USB 采集卡与桌面合成，窗口模式无法做到 1 帧以内。
- 未做多显示器 DPI 切换的实时重排（启动时按当前 DPI 布局）。

## 更新日志

### 1.2.1

- 修复：切换设备后点「激活」不出图（失败后永久降级到 Media Foundation、以及自动重启与手动激活打架）
- 修复：手动停用后切换设备会被擅自重新开图

### 1.2.0

- 延迟优化：收到帧立即上屏、绘制不再持锁、全屏 1:1 快路径、MJPG 解码零拷贝
- 新增"低延迟绘制"选项
- 新增 `--paint-fast`、`--perf` 中的 `pipe` 指标

### 1.1.0

- 新增音频监听回放（waveOut）
- 音频采集/播放全部移出界面线程，修复卡死
- 参数改动实时保存
- 新增"播放采集的声音"选项

### 1.0.0

- DirectShow 采集 + Media Foundation 兜底
- 全屏预览
- 设备拔出检测与自动重连
- 深色自绘界面

## 许可证

[MIT](LICENSE)

## 致谢

DirectShow 互操作部分参考了 DirectShow SDK 与公开的接口定义；界面配色与控件由本项目自行实现，未使用第三方 UI 库。
