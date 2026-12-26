# 静屏 QuietScreen

278 KB 的 Windows 小工具，单文件，双击即用。

- **传完自动关机**：网盘、Steam 挂着下，下载停了 5 分钟自动关机，留 60 秒可取消
- **定时**：到点息屏（关闭显示器）、关机
- **监控**：下载曲线、磁盘读写、CPU、内存、公网 IP、测速
- **进程**：每个应用带自己的图标，按 CPU、内存、磁盘排序，双击复制，右键结束；同一页可切到「性能」，看 CPU、内存、每块磁盘、每张网卡、显卡的占用卡片与波形
- **设备**：切换麦克风与扬声器、拖音量条、调外接屏亮度、看硬件与蓝牙，蓝牙分「已连接 / 已配对」并可手动刷新
- **设置**：五套主题、自定义配色、背景图、深夜模式、开机自启、关掉后仍可呼出、呼出热键、防窥热键

## 下载

[**QuietScreen-2.15.10.exe**](https://github.com/ango-v/quiet-screen/releases/latest/download/QuietScreen-2.15.10.exe) · 278 KB · Windows 10 / 11

首次运行可能弹 SmartScreen，选"更多信息 → 仍要运行"。要结束系统进程或调硬件时，右键"以管理员身份运行"。`Ctrl + Shift + ~` 在任何窗口都能把它叫到前台，退出了也能按；点「×」主窗口退出，后台只留一个监听，不要就在设置里关掉。

<p align="center"><img src="docs/screenshots/timer-wide.png" width="820"></p>

## 定时

时、分、秒三个滚轮，转到几点就几点，双击也能直接敲数字，秒从 59 再往上滚就是 00。

到点做什么，自己选：

- **息屏**——关掉显示器，背光真正熄灭；鼠标碰不亮，左键双击（或按键盘任意键）才醒。
- **关机**——留 60 秒缓冲，想起来还能取消。

<p align="center">
  <img src="docs/screenshots/timer-blackout.png" width="360">
  <img src="docs/screenshots/timer-shutdown.png" width="360">
</p>

## 监控

挂机时最常看的一页。窗口拖成窄条贴在角落，就是一块仪表盘。

- **网速**：当前速率的大字 + 近 60 秒曲线，右上角标一句"优 / 良 / 一般 / 偏慢 / 空闲"。
- **谁在写盘**：磁盘、CPU、内存三张小卡。点哪一张，直接跳到进程页按那个排序。
- **负载走势**：CPU、磁盘、上行三条线放在一起，最近 60 秒的变化。
- **当前出口**：网卡、公网 IP、带宽、运营商、时区。
- **测速**：跑一次，出这条线的带宽上限。
- **传完自动关机**：在这页底部，一个开关。

<p align="center"><img src="docs/screenshots/monitor-day.png" width="820"></p>

## 进程

每行带应用自己的图标，按 CPU、内存、磁盘排序，双击复制进程名，选中后右键结束。

顶上「进程 / 性能」两页切换：性能页是 CPU、内存、每块磁盘、每张网卡、显卡的占用卡片与波形，进这一页才采集。

<p align="center"><img src="docs/screenshots/process.png" width="820"></p>

## 设备

**麦克风与扬声器**：点一下就换，不用翻三层设置；扬声器音量在卡片顶部直接拖。

<p align="center"><img src="docs/screenshots/device-audio.png" width="820"></p>

**显示器亮度**：外接屏也能调，笔记本内屏之外的不用去按屏幕按钮。

**本机硬件**：显示器型号与主副、显卡、内存条数与代数、硬盘是固态还是机械、键鼠型号。

<p align="center"><img src="docs/screenshots/device-display.png" width="820"></p>

**蓝牙设备**：配对过的耳机、键鼠、手柄都在列表里，正连着的排最前面标「已连接」，其余标「已配对」。插拔后 8 秒内自己跟上，右下角也能立刻刷新。

<p align="center"><img src="docs/screenshots/device-bluetooth.png" width="820"></p>

## 设置

五套主题点色块即时切换，也能自己挑主色、铺一张背景图。

行为开关：深夜模式、传完自动关机、开机自动启动、关掉后仍可呼出，加两个热键——`Ctrl + Shift + ~` 呼出窗口（不需要管理员权限），`Ctrl + Alt + B` 一键息屏。

<p align="center"><img src="docs/screenshots/settings.png" width="820"></p>

## 手感

**任意一行双击即复制**——IP、网关、进程名、速率都一样，顶部弹「✓ 已复制」，一秒半自己消失。

<p align="center"><img src="docs/screenshots/copy-toast.png" width="820"></p>

窗口在 420×572 竖条和 900×620 宽版之间切换，点左上角那个键就从中间平滑长开、再收回去，内容跟着一起走。四边四角都能拖。接两块屏时，窗口默认落在副屏。

## 限制

- 只有 Windows 10 / 11。
- 外接屏调亮度需要屏幕支持 DDC/CI。
- 只有中文界面。

---

单文件、无安装。开着「关掉后仍可呼出」时后台留一个几 MB 的监听，关掉开关就彻底退出。有 bug 或者想要的功能，开 issue。
