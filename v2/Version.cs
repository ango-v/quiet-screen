using System.Reflection;

// 版本号只有一个来源：这里的字符串 + AppState.Version 常量，两处必须同时改。
// 规则：Major = 形态重构（换壳、增删主页面结构）；Minor = 一次看得见的功能；
//       Patch = 修 bug、调数值、改文案。界面上侧栏底部那行浅字读的是 AppState.Version。
[assembly: AssemblyVersion("2.15.10.0")]
[assembly: AssemblyFileVersion("2.15.10.0")]
[assembly: AssemblyTitle("静屏 QuietScreen")]
[assembly: AssemblyProduct("静屏 QuietScreen")]
[assembly: AssemblyDescription("定时熄屏防窥 · 桌面仪表盘")]
