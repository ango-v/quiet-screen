# 静屏 QuietScreen

> 凌晨一点，百度网盘和 Steam 一起在下，你不知道哪个先完，困得眼睛都睁不开，还不敢走。

**它只看全机的下行流量和磁盘写入，两样都静下来满 5 分钟，才替你关机。**在下的是网盘、Steam、浏览器还是别的什么，它不用知道。

关机前留 60 秒，爬起来还能点取消。

230 KB，单文件，Windows 双击就跑。

<p align="center"><img src="docs/screenshots/timer-wide.png" width="820"></p>

## 定时

时、分、秒三个滚轮，转到几点就几点，双击也能直接敲数字，秒从 59 再往上滚就是 00。

到点做什么，自己选：

- **黑屏**——屏幕全黑，碰一下鼠标就回来。
- **锁屏**——等同按 Win+L，回来要输密码。
- **关机**——留 60 秒缓冲，想起来还能取消。
- **防窥**——本机黑屏，抓屏软件抓不到画面，远程那台照常能看桌面。

<p align="center">
  <img src="docs/screenshots/timer-blackout.png" width="360">
  <img src="docs/screenshots/timer-shutdown.png" width="360">
</p>

左侧是黑屏模式，右侧是关机模式——选什么，整块界面的颜色就跟着换成什么。

## 监控

挂机时最常看的一页。窗口拖成窄条贴在角落，就是一块仪表盘。

- **网速**：当前速率的大字 + 近 60 秒曲线，右上角一句"优 / 良 / 一般 / 偏慢 / 空闲"，是好是坏不用自己判断。
- **谁在写盘**：磁盘、CPU、内存三张小卡。点哪一张，直接跳到进程页按那个排序。
- **负载走势**：CPU、磁盘、上行三条线放在一起，最近 60 秒谁在吃资源一目了然。
- **当前出口**：网卡、公网 IP、带宽、运营商、时区，也告诉你走的是宽带、移动网络还是代理。
- **测速**：跑一次，出这条线的带宽上限。
- **传完自动关机**：就是开头那个开关，在这页底部。

<p align="center"><img src="docs/screenshots/monitor-day.png" width="820"></p>

## 进程

按 CPU、内存、磁盘排序，谁在偷吃资源一眼看到。双击复制进程名，选中后右键结束。

<p align="center"><img src="docs/screenshots/process.png" width="820"></p>

## 设备

Windows 藏起来的那几个入口，摆在一页上。

**切默认麦克风和扬声器**，点一下就换，不用翻三层设置。

<p align="center"><img src="docs/screenshots/device-audio.png" width="820"></p>

**调显示器亮度**。外接屏也能调，笔记本内屏之外的不用去按按钮。屏幕不支持调光的，它会老实写"不可调"。

**看清这台机器**：显示器型号与主副、显卡、内存条数与代数、硬盘是固态还是机械、键鼠型号。

<p align="center"><img src="docs/screenshots/device-display.png" width="820"></p>

**已配对的蓝牙设备**也列在这儿，耳机、键鼠、手柄，谁连着、谁在待命。

<p align="center"><img src="docs/screenshots/device-bluetooth.png" width="820"></p>

## 设置

五套主题，点色块即时切换；也能自己挑一个主色，整套配色跟着变，还能铺一张背景图当底。

行为开关：深夜模式、传完自动关机、开机自动启动，以及一个退出防窥的热键。

<p align="center"><img src="docs/screenshots/settings.png" width="820"></p>

## 手感

**任意一行双击即复制**——IP、网关、进程名、速率都一样，顶部弹「✓ 已复制」，一秒半自己消失。

<p align="center"><img src="docs/screenshots/copy-toast.png" width="820"></p>

窗口能在 420×572 竖条和 900×620 宽版之间切换，四边四角都能拖，拉出来的尺寸会记住。接两块屏时，窗口默认落在副屏。

## 下载

[**QuietScreen-2.9.1.exe**](QuietScreen-2.9.1.exe) · 230 KB

首次运行可能弹 SmartScreen，选"更多信息 → 仍要运行"。要结束系统进程或调硬件时，右键"以管理员身份运行"。

关窗口是最小化到托盘，不是退出。

## 限制

- 只有 Windows 10 / 11。
- 外接屏调亮度需要屏幕支持 DDC/CI，走转接器或电视的那块屏可能调不了。
- 只有中文界面。

---

单文件、无安装、无后台服务。有 bug 或者想要的功能，开 issue。
