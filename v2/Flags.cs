using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace QuietScreen
{
    /// <summary>
    /// 国旗：每个国家一行紧凑的绘制指令，用时解析一次、渲染成小位图缓存。
    /// 不读任何外部图片、不占额外文件，编译进 exe 的就是几十行字符串（约 8 KB）。
    /// 相比塞一张旗图集（60 面 PNG 约 100 KB，还要 GDI 解码），体积小一个数量级，
    /// 而且矢量指令在 150% DPI 下不会糊。
    ///
    /// 指令集（x/y/w/h 都是 0..1 相对旗宽/高；直径、线宽、星半径相对旗高）：
    ///   F:#c                      整幅铺色
    ///   R:#c,x,y,w,h              矩形（条纹、色块）
    ///   C:#c,cx,cy,d              实心圆
    ///   O:#c,strokeW,cx,cy,d      圆环（印度轮、阿根廷日轮）
    ///   S:#c,cx,cy,r              五角星
    ///   L:#c,strokeW,x1,y1,x2,y2  线段（米字斜线、十字）
    ///   P:#c,x1 y1 x2 y2 ...      多边形（枫叶、巴西菱形、捷克三角）
    ///   G:#c,nx,ny,x,y,w,h        交错点阵（美国 50 星在这个尺寸上只能这么画）
    /// </summary>
    static class Flags
    {
        static readonly Dictionary<string, string> T =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // ---- 东亚 / 东南亚 ----
            { "CN", "F:#ee1c25;S:#ffde00,0.24,0.30,0.19;S:#ffde00,0.44,0.13,0.065;S:#ffde00,0.52,0.29,0.065;S:#ffde00,0.46,0.50,0.065;S:#ffde00,0.33,0.66,0.065" },
            { "HK", "F:#de2910;C:#ffffff,0.500,0.335,0.23;C:#ffffff,0.602,0.451,0.23;C:#ffffff,0.563,0.629,0.23;C:#ffffff,0.437,0.629,0.23;C:#ffffff,0.398,0.451,0.23;C:#ffffff,0.500,0.500,0.16" },
            { "MO", "F:#00785e;C:#ffffff,0.500,0.520,0.24;C:#ffffff,0.420,0.445,0.19;C:#ffffff,0.580,0.445,0.19;C:#ffffff,0.500,0.395,0.19;S:#ffde00,0.500,0.285,0.055" },
            { "TW", "F:#fe0000;R:#000095,0,0,0.50,0.50;C:#ffffff,0.25,0.25,0.30" },
            { "JP", "F:#ffffff;C:#bc002d,0.50,0.50,0.54" },
            { "KR", "F:#ffffff;C:#cd2e3a,0.50,0.42,0.40;C:#0047a0,0.50,0.58,0.40;C:#cd2e3a,0.40,0.50,0.20;C:#0047a0,0.60,0.50,0.20;L:#000000,0.045,0.09,0.15,0.23,0.15;L:#000000,0.045,0.09,0.26,0.23,0.26;L:#000000,0.045,0.77,0.15,0.91,0.15;L:#000000,0.045,0.77,0.26,0.91,0.26;L:#000000,0.045,0.09,0.85,0.23,0.85;L:#000000,0.045,0.09,0.74,0.23,0.74;L:#000000,0.045,0.77,0.85,0.91,0.85;L:#000000,0.045,0.77,0.74,0.91,0.74" },
            { "KP", "F:#024fa2;R:#ed1c27,0,0.17,1,0.66;R:#ffffff,0,0.155,1,0.022;R:#ffffff,0,0.828,1,0.022;C:#ffffff,0.28,0.50,0.42;S:#ed1c27,0.28,0.50,0.15" },
            { "MN", "F:#c4272e;R:#015197,0.3333,0,0.3334,1;C:#f9cf02,0.50,0.50,0.14" },
            { "VN", "F:#da251d;S:#ffff00,0.50,0.50,0.27" },
            { "TH", "F:#a51931;R:#ffffff,0,0.1667,1,0.1666;R:#2d2a4a,0,0.3333,1,0.3334;R:#ffffff,0,0.6667,1,0.1666" },
            { "LA", "F:#ce1126;R:#002868,0,0.25,1,0.50;C:#ffffff,0.50,0.50,0.32" },
            { "KH", "F:#032ea1;R:#e00025,0,0.25,1,0.50;R:#ffffff,0.375,0.36,0.05,0.26;R:#ffffff,0.455,0.32,0.05,0.30;R:#ffffff,0.535,0.32,0.05,0.30;R:#ffffff,0.615,0.36,0.05,0.26;R:#ffffff,0.355,0.585,0.29,0.03" },
            { "MM", "F:#fecb00;R:#34b233,0,0.3333,1,0.3334;R:#ea2839,0,0.6667,1,0.3333;S:#ffffff,0.50,0.50,0.20" },
            { "MY", "F:#ffffff;R:#cc0001,0,0,1,0.0714;R:#cc0001,0,0.1429,1,0.0714;R:#cc0001,0,0.2857,1,0.0714;R:#cc0001,0,0.4286,1,0.0714;R:#cc0001,0,0.5714,1,0.0714;R:#cc0001,0,0.7143,1,0.0714;R:#cc0001,0,0.8571,1,0.0714;R:#010066,0,0,0.50,0.50;C:#ffcc00,0.22,0.25,0.34;C:#010066,0.30,0.23,0.28;S:#ffcc00,0.38,0.17,0.06" },
            { "SG", "F:#ef3340;R:#ffffff,0,0.50,1,0.50;C:#ffffff,0.22,0.27,0.34;C:#ef3340,0.30,0.26,0.28;S:#ffffff,0.36,0.17,0.055;S:#ffffff,0.44,0.24,0.055;S:#ffffff,0.41,0.33,0.055;S:#ffffff,0.34,0.38,0.055;S:#ffffff,0.28,0.30,0.055" },
            { "ID", "F:#ce1126;R:#ffffff,0,0.50,1,0.50" },
            { "PH", "F:#0038a8;R:#ce1126,0,0.50,1,0.50;P:#ffffff,0 0 0.50 0 0.50 0.50;C:#fcd116,0.17,0.25,0.17;S:#fcd116,0.22,0.13,0.05;S:#fcd116,0.07,0.36,0.05;S:#fcd116,0.28,0.40,0.05" },
            { "BN", "F:#f7e017;L:#ffffff,0.115,0,0.10,1,0.985;L:#000000,0.075,0,0.175,1,0.94;C:#ce1126,0.44,0.50,0.32;C:#f7e017,0.44,0.50,0.15;C:#ffffff,0.46,0.42,0.09" },

            // ---- 南亚 / 西亚 / 中亚 ----
            { "IN", "F:#ff9933;R:#ffffff,0,0.3333,1,0.3334;R:#138808,0,0.6667,1,0.3333;O:#000080,0.055,0.50,0.50,0.30;L:#000080,0.035,0.50,0.35,0.50,0.65;L:#000080,0.035,0.35,0.50,0.65,0.50;L:#000080,0.035,0.395,0.395,0.605,0.605;L:#000080,0.035,0.395,0.605,0.605,0.395" },
            { "PK", "F:#01411c;R:#ffffff,0,0,0.25,1;C:#ffffff,0.60,0.42,0.36;C:#01411c,0.67,0.40,0.31;S:#ffffff,0.73,0.29,0.075" },
            { "BD", "F:#006a4e;C:#f42a41,0.46,0.50,0.44" },
            { "LK", "F:#ffb700;R:#005641,0.08,0.08,0.155,0.84;R:#ff7900,0.25,0.08,0.155,0.84;R:#8d153a,0.43,0.08,0.49,0.84;C:#ffb700,0.67,0.50,0.24" },
            { "NP", "F:#ffffff;P:#003893,0.020 0.020 0.455 0.363 0.258 0.530 0.560 0.828 0.560 0.980 0.020 0.980;P:#ffffff,0.047 0.068 0.439 0.377 0.261 0.527 0.533 0.795 0.533 0.932 0.047 0.932;P:#dc143c,0.074 0.116 0.422 0.390 0.264 0.524 0.506 0.762 0.506 0.884 0.074 0.884;C:#ffffff,0.205,0.275,0.115;C:#dc143c,0.245,0.270,0.080;C:#ffffff,0.300,0.760,0.130" },
            { "AF", "F:#000000;R:#d32011,0,0.3333,1,0.3334;R:#007a36,0,0.6667,1,0.3333;C:#ffffff,0.5,0.5,0.16" },
            { "IR", "F:#239f40;R:#ffffff,0,0.3333,1,0.3334;R:#da0000,0,0.6667,1,0.3333;C:#da0000,0.5,0.5,0.14" },
            { "IQ", "F:#ce1126;R:#ffffff,0,0.3333,1,0.3334;R:#000000,0,0.6667,1,0.3333;R:#007a3d,0.30,0.42,0.07,0.05;R:#007a3d,0.42,0.42,0.07,0.05;R:#007a3d,0.54,0.42,0.07,0.05" },
            { "SA", "F:#006c35;R:#ffffff,0,0.38,0.72,0.055;R:#ffffff,0,0.55,0.58,0.045" },
            { "AE", "F:#00732f;R:#ffffff,0,0.3333,1,0.3334;R:#000000,0,0.6667,1,0.3333;R:#ff0000,0,0,0.25,1" },
            { "QA", "F:#8a1538;P:#ffffff,0 0 0.30 0 0.345 0.125 0.30 0.25 0.345 0.375 0.30 0.50 0.345 0.625 0.30 0.75 0.345 0.875 0.30 1 0 1" },
            { "KW", "F:#007a3d;R:#ffffff,0,0.3333,1,0.3334;R:#ce1126,0,0.6667,1,0.3333;P:#000000,0 0 0.28 0.5 0 1" },
            { "IL", "F:#ffffff;R:#0038b8,0,0.12,1,0.10;R:#0038b8,0,0.78,1,0.10;L:#0038b8,0.05,0.50,0.33,0.64,0.56;L:#0038b8,0.05,0.64,0.56,0.36,0.56;L:#0038b8,0.05,0.36,0.56,0.50,0.33;L:#0038b8,0.05,0.50,0.67,0.36,0.44;L:#0038b8,0.05,0.36,0.44,0.64,0.44;L:#0038b8,0.05,0.64,0.44,0.50,0.67" },
            { "TR", "F:#e30a17;C:#ffffff,0.36,0.50,0.52;C:#e30a17,0.43,0.50,0.42;S:#ffffff,0.53,0.50,0.105" },
            { "KZ", "F:#00afca;C:#fec50c,0.50,0.45,0.34" },
            { "UZ", "F:#0099b5;R:#ffffff,0,0.30,1,0.07;R:#da291c,0,0.315,1,0.025;R:#1eb53a,0,0.37,1,0.63;C:#ffffff,0.13,0.14,0.17;C:#0099b5,0.15,0.14,0.12;S:#ffffff,0.22,0.10,0.048;S:#ffffff,0.27,0.16,0.048;S:#ffffff,0.22,0.22,0.048" },

            // ---- 北美 ----
            { "US", "F:#ffffff;R:#b22234,0,0,1,0.0769;R:#b22234,0,0.1538,1,0.0769;R:#b22234,0,0.3077,1,0.0769;R:#b22234,0,0.4615,1,0.0769;R:#b22234,0,0.6154,1,0.0769;R:#b22234,0,0.7692,1,0.0769;R:#b22234,0,0.9231,1,0.0769;R:#3c3b6e,0,0,0.40,0.5385;G:#ffffff,11,9,0.035,0.045,0.33,0.45" },
            { "CA", "F:#ffffff;R:#d80621,0,0,0.25,1;R:#d80621,0.75,0,0.25,1;P:#d80621,0.500 0.266 0.543 0.349 0.630 0.313 0.601 0.413 0.702 0.400 0.658 0.500 0.730 0.514 0.601 0.601 0.615 0.709 0.514 0.644 0.500 0.766 0.486 0.644 0.385 0.709 0.403 0.601 0.270 0.514 0.342 0.500 0.298 0.400 0.457 0.413 0.403 0.313 0.457 0.349" },
            { "MX", "F:#006847;R:#ffffff,0.3333,0,0.3334,1;R:#ce1126,0.6667,0,0.3333,1;C:#7a4a1f,0.50,0.50,0.22;C:#0057a8,0.46,0.47,0.09" },
            { "CU", "F:#002a8f;R:#ffffff,0,0.20,1,0.20;R:#ffffff,0,0.60,1,0.20;P:#cf142b,0 0 0.45 0.5 0 1;C:#ffffff,0.15,0.5,0.13" },
            { "DO", "F:#002d62;R:#ce1126,0,0.5,0.5,0.5;R:#ce1126,0.5,0,0.5,0.5;R:#ffffff,0,0.44,1,0.12;R:#ffffff,0.44,0,0.12,1" },
            { "JM", "F:#009b3a;P:#000000,0 0 0.5 0.5 0 1;P:#000000,1 0 0.5 0.5 1 1;L:#fed100,0.11,0,0,1,1;L:#fed100,0.11,1,0,0,1" },

            // ---- 南美 ----
            { "BR", "F:#009c3b;P:#ffdf00,0.50 0.10 0.88 0.50 0.50 0.90 0.12 0.50;C:#002776,0.50,0.50,0.46;L:#ffffff,0.045,0.30,0.34,0.68,0.64;G:#ffffff,4,2,0.42,0.56,0.22,0.10" },
            { "AR", "F:#74acdf;R:#ffffff,0,0.3333,1,0.3334;C:#f6b40e,0.50,0.50,0.22" },
            { "CL", "F:#ffffff;R:#d52b1e,0,0.50,1,0.50;R:#0039a6,0,0,0.3333,0.50;S:#ffffff,0.1667,0.25,0.09" },
            { "PE", "F:#d91023;R:#ffffff,0.3333,0,0.3334,1" },
            { "CO", "F:#fcd116;R:#003893,0,0.50,1,0.25;R:#ce1126,0,0.75,1,0.25" },
            { "VE", "F:#ffcc00;R:#00247d,0,0.3333,1,0.3334;R:#cf142b,0,0.6667,1,0.3333;S:#ffffff,0.290,0.420,0.042;S:#ffffff,0.350,0.370,0.042;S:#ffffff,0.420,0.340,0.042;S:#ffffff,0.470,0.328,0.042;S:#ffffff,0.530,0.328,0.042;S:#ffffff,0.580,0.340,0.042;S:#ffffff,0.650,0.370,0.042;S:#ffffff,0.710,0.420,0.042" },
            { "UY", "F:#ffffff;R:#0038a8,0,0.1111,1,0.1111;R:#0038a8,0,0.3333,1,0.1111;R:#0038a8,0,0.5556,1,0.1111;R:#0038a8,0,0.7778,1,0.1111;R:#ffffff,0,0,0.34,0.4444;C:#f6b40e,0.16,0.22,0.26" },
            { "EC", "F:#ffdd00;R:#0033a0,0,0.5,1,0.25;R:#ef3340,0,0.75,1,0.25;C:#8b7355,0.50,0.45,0.16" },
            { "BO", "F:#d52b1e;R:#f9e300,0,0.3333,1,0.3334;R:#007934,0,0.6667,1,0.3333" },
            { "PY", "F:#d52b1e;R:#ffffff,0,0.3333,1,0.3334;R:#0038a8,0,0.6667,1,0.3333;C:#f6b40e,0.50,0.50,0.13" },
            { "GY", "F:#009e49;P:#ffffff,0.05 0 1 0.5 0.05 1;P:#fcd116,0.05 0.05 0.955 0.5 0.05 0.95;P:#ce1126,0.05 0.20 0.62 0.5 0.05 0.80" },

            // ---- 欧洲 ----
            { "GB", "F:#012169;L:#ffffff,0.185,0,0,1,1;L:#ffffff,0.185,1,0,0,1;L:#c8102e,0.075,0,0,1,1;L:#c8102e,0.075,1,0,0,1;R:#ffffff,0,0.335,1,0.33;R:#ffffff,0.36,0,0.28,1;R:#c8102e,0,0.40,1,0.20;R:#c8102e,0.42,0,0.16,1" },
            { "IE", "F:#169b62;R:#ffffff,0.3333,0,0.3334,1;R:#ff883e,0.6667,0,0.3333,1" },
            { "FR", "F:#002395;R:#ffffff,0.3333,0,0.3334,1;R:#ed2939,0.6667,0,0.3333,1" },
            { "DE", "F:#000000;R:#dd0000,0,0.3333,1,0.3334;R:#ffce00,0,0.6667,1,0.3333" },
            { "NL", "F:#ae1c28;R:#ffffff,0,0.3333,1,0.3334;R:#21468b,0,0.6667,1,0.3333" },
            { "BE", "F:#000000;R:#fdda24,0.3333,0,0.3334,1;R:#ef3340,0.6667,0,0.3333,1" },
            { "LU", "F:#ef3340;R:#ffffff,0,0.3333,1,0.3334;R:#00a1de,0,0.6667,1,0.3333" },
            { "CH", "F:#ff0000;R:#ffffff,0.42,0.20,0.16,0.60;R:#ffffff,0.22,0.40,0.56,0.20" },
            { "AT", "F:#ed2939;R:#ffffff,0,0.3333,1,0.3334;R:#ed2939,0,0.6667,1,0.3333" },
            { "PL", "F:#ffffff;R:#dc143c,0,0.50,1,0.50" },
            { "CZ", "F:#ffffff;R:#d7141a,0,0.50,1,0.50;P:#11457e,0 0 0.50 0.50 0 1" },
            { "SK", "F:#ffffff;R:#0b4ea2,0,0.3333,1,0.3334;R:#ee1c25,0,0.6667,1,0.3333;C:#ee1c25,0.36,0.50,0.24" },
            { "HU", "F:#ce2939;R:#ffffff,0,0.3333,1,0.3334;R:#477050,0,0.6667,1,0.3333" },
            { "RO", "F:#002b7f;R:#fcd116,0.3333,0,0.3334,1;R:#ce1126,0.6667,0,0.3333,1" },
            { "BG", "F:#ffffff;R:#00966e,0,0.3333,1,0.3334;R:#d62612,0,0.6667,1,0.3333" },
            { "IT", "F:#008c45;R:#ffffff,0.3333,0,0.3334,1;R:#cd212a,0.6667,0,0.3333,1" },
            { "ES", "F:#aa151b;R:#f1bf00,0,0.25,1,0.50;C:#aa151b,0.30,0.50,0.10" },
            { "PT", "F:#046a38;R:#da291c,0.40,0,0.60,1;C:#ffe900,0.40,0.50,0.55;C:#da291c,0.40,0.50,0.28" },
            { "GR", "F:#ffffff;R:#0d5eaf,0,0,1,0.1111;R:#0d5eaf,0,0.2222,1,0.1111;R:#0d5eaf,0,0.4444,1,0.1111;R:#0d5eaf,0,0.6667,1,0.1111;R:#0d5eaf,0,0.8889,1,0.1111;R:#0d5eaf,0,0,0.3667,0.5556;R:#ffffff,0,0.2222,0.3667,0.1111;R:#ffffff,0.1481,0,0.0723,0.5556" },
            { "SE", "F:#006aa7;R:#fecc00,0,0.40,1,0.20;R:#fecc00,0.30,0,0.16,1" },
            { "NO", "F:#ba0c2f;R:#ffffff,0,0.375,1,0.25;R:#ffffff,0.28,0,0.22,1;R:#00205b,0,0.435,1,0.13;R:#00205b,0.325,0,0.13,1" },
            { "DK", "F:#c8102e;R:#ffffff,0,0.42,1,0.16;R:#ffffff,0.32,0,0.14,1" },
            { "FI", "F:#ffffff;R:#003580,0,0.40,1,0.20;R:#003580,0.30,0,0.16,1" },
            { "IS", "F:#02529c;R:#ffffff,0,0.40,1,0.20;R:#ffffff,0.30,0,0.16,1;R:#dc1e35,0,0.44,1,0.11;R:#dc1e35,0.345,0,0.07,1" },
            { "EE", "F:#0072ce;R:#000000,0,0.3333,1,0.3334;R:#ffffff,0,0.6667,1,0.3333" },
            { "LV", "F:#9e3039;R:#ffffff,0,0.40,1,0.20" },
            { "LT", "F:#fdb913;R:#006a44,0,0.3333,1,0.3334;R:#c1272d,0,0.6667,1,0.3333" },
            { "UA", "F:#0057b7;R:#ffd700,0,0.50,1,0.50" },
            { "BY", "F:#c8313e;R:#ffffff,0,0,0.20,1;R:#c8313e,0.025,0.09,0.15,0.055;R:#c8313e,0.025,0.24,0.15,0.055;R:#c8313e,0.025,0.39,0.15,0.055;R:#c8313e,0.025,0.54,0.15,0.055;R:#c8313e,0.025,0.69,0.15,0.055;R:#c8313e,0.025,0.84,0.15,0.055" },
            { "RU", "F:#ffffff;R:#0039a6,0,0.3333,1,0.3334;R:#d52b1e,0,0.6667,1,0.3333" },
            { "HR", "F:#ff0000;R:#ffffff,0,0.3333,1,0.3334;R:#171796,0,0.6667,1,0.3333;C:#e8112d,0.50,0.50,0.30" },
            { "RS", "F:#c6363c;R:#0c4076,0,0.3333,1,0.3334;R:#ffffff,0,0.6667,1,0.3333;C:#edb92e,0.38,0.50,0.20" },
            { "SI", "F:#ffffff;R:#005da4,0,0.3333,1,0.3334;R:#ed1c24,0,0.6667,1,0.3333;C:#ed1c24,0.36,0.42,0.18" },

            // ---- 大洋洲 / 非洲 ----
            { "AU", "F:#00247d;L:#ffffff,0.09,0,0,0.5,0.5;L:#ffffff,0.09,0.5,0,0,0.5;L:#c8102e,0.04,0,0,0.5,0.5;L:#c8102e,0.04,0.5,0,0,0.5;R:#ffffff,0,0.20,0.5,0.10;R:#ffffff,0.20,0,0.10,0.5;R:#c8102e,0,0.23,0.5,0.05;R:#c8102e,0.225,0,0.05,0.5;S:#ffffff,0.72,0.30,0.075;S:#ffffff,0.80,0.48,0.075;S:#ffffff,0.80,0.20,0.055;S:#ffffff,0.90,0.40,0.055;S:#ffffff,0.72,0.62,0.055;S:#ffffff,0.16,0.72,0.09" },
            { "NZ", "F:#00247d;L:#ffffff,0.09,0,0,0.5,0.5;L:#ffffff,0.09,0.5,0,0,0.5;L:#c8102e,0.04,0,0,0.5,0.5;L:#c8102e,0.04,0.5,0,0,0.5;R:#ffffff,0,0.20,0.5,0.10;R:#ffffff,0.20,0,0.10,0.5;R:#c8102e,0,0.23,0.5,0.05;R:#c8102e,0.225,0,0.05,0.5;S:#cc142b,0.72,0.30,0.075;S:#cc142b,0.80,0.48,0.075;S:#cc142b,0.80,0.20,0.055;S:#cc142b,0.90,0.40,0.055;S:#cc142b,0.72,0.62,0.055" },
            { "FJ", "F:#68bfe5;R:#002868,0,0,1,0.44;L:#ffffff,0.09,0,0,0.44,0.44;L:#ffffff,0.09,0.44,0,0,0.44;R:#ffffff,0,0.18,0.44,0.08;R:#ffffff,0.18,0,0.08,0.44;R:#c8102e,0,0.20,0.44,0.04;R:#c8102e,0.20,0,0.04,0.44;C:#ffffff,0.72,0.68,0.30" },
            { "ZA", "F:#de3831;R:#002395,0,0.50,1,0.50;P:#000000,0 0.10 0.26 0.50 0 0.90;L:#ffffff,0.165,0.010,0.065,0.285,0.50;L:#ffffff,0.165,0.285,0.50,0.010,0.935;L:#ffb612,0.13,0.010,0.075,0.285,0.50;L:#ffb612,0.13,0.285,0.50,0.010,0.925;L:#007a4d,0.19,0.020,0.165,0.275,0.50;L:#007a4d,0.19,0.275,0.50,0.020,0.835;R:#007a4d,0.255,0.405,0.745,0.19" },
            { "EG", "F:#ce1126;R:#ffffff,0,0.3333,1,0.3334;R:#000000,0,0.6667,1,0.3333;C:#c09300,0.50,0.50,0.12" },
            { "NG", "F:#008751;R:#ffffff,0.3333,0,0.3334,1" },
            { "GH", "F:#ce1126;R:#fcd116,0,0.3333,1,0.3334;R:#006b3f,0,0.6667,1,0.3333;S:#000000,0.50,0.50,0.14" },
            { "SN", "F:#00853f;R:#fdef42,0.3333,0,0.3334,1;R:#e31b23,0.6667,0,0.3333,1;S:#00853f,0.50,0.50,0.15" },
            { "KE", "F:#000000;R:#ffffff,0,0.29,1,0.04;R:#bb0000,0,0.33,1,0.34;R:#ffffff,0,0.67,1,0.04;R:#006600,0,0.71,1,0.29;P:#bb0000,0.42 0.28 0.58 0.28 0.50 0.80" },
            { "ET", "F:#078930;R:#fcdd09,0,0.3333,1,0.3334;R:#da121a,0,0.6667,1,0.3333;C:#0f47af,0.50,0.50,0.32;S:#fcdd09,0.50,0.47,0.075" },
            { "MA", "F:#c1272d;S:#006233,0.50,0.50,0.26" },
            { "TN", "F:#e70013;C:#ffffff,0.45,0.50,0.50;C:#e70013,0.50,0.50,0.38;C:#e70013,0.55,0.50,0.30;S:#e70013,0.52,0.47,0.06" },
            { "DZ", "F:#006233;R:#ffffff,0.5,0,0.5,1;C:#d21034,0.45,0.50,0.48;C:#ffffff,0.54,0.50,0.42;S:#d21034,0.60,0.50,0.11" },
            { "LY", "F:#239e46;R:#000000,0,0.25,1,0.50;R:#e70013,0,0.75,1,0.25;C:#ffffff,0.50,0.50,0.16" },
            { "TZ", "F:#1eb53a;P:#00a3dd,0 1 1 0 1 1;L:#fcd116,0.22,0,0.62,1,0.38;L:#000000,0.15,0,0.62,1,0.38" },
        };

        /// <summary>有没有这个国家的规则（没有就走旧的三色兜底）。</summary>
        public static bool Has(string cc)
        {
            return cc != null && T.ContainsKey(cc.Trim());
        }

        public static List<string> Codes()
        {
            List<string> l = new List<string>(T.Keys);
            l.Sort(StringComparer.Ordinal);
            return l;
        }

        // 一次只显示一面旗，缓存一张就够；尺寸变了（换 DPI、拉伸窗口）才重建
        static string lastKey;
        static Bitmap lastBmp;

        public static bool Draw(Graphics g, RectangleF r, string cc)
        {
            string c = (cc ?? "").Trim().ToUpperInvariant();
            if (c.Length == 0 || !T.ContainsKey(c)) return false;

            int w = (int)Math.Ceiling(r.Width), h = (int)Math.Ceiling(r.Height);
            if (w < 2 || h < 2) return true;
            string key = c + "|" + w + "x" + h;
            if (lastBmp == null || lastKey != key)
            {
                if (lastBmp != null) { lastBmp.Dispose(); lastBmp = null; }
                lastBmp = Build(c, w, h);
                lastKey = key;
            }

            using (GraphicsPath clip = Theme.Round(r, Dpi.F(3.5f)))
            {
                GraphicsState st = g.Save();
                g.SetClip(clip);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(lastBmp, r.X, r.Y, r.Width, r.Height);
                g.Restore(st);
                using (Pen p = new Pen(Color.FromArgb(55, 0, 0, 0), Dpi.F(1)))
                    g.DrawPath(p, clip);
            }
            return true;
        }

        static Bitmap Build(string cc, int w, int h)
        {
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                Theme.Smooth(g);
                g.Clear(Color.White);
                Paint(g, new RectangleF(0, 0, w, h), T[cc]);
            }
            return bmp;
        }

        static float N(string s)
        {
            float v;
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            return v;
        }

        static Color Col(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return Color.White;
            if (s[0] == '#') s = s.Substring(1);
            if (s.Length == 3)
                s = s.Substring(0, 1) + s.Substring(0, 1)
                  + s.Substring(1, 1) + s.Substring(1, 1)
                  + s.Substring(2, 1) + s.Substring(2, 1);
            int v;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                return Color.White;
            return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
        }

        static void Paint(Graphics g, RectangleF r, string spec)
        {
            string[] cmds = spec.Split(';');
            for (int i = 0; i < cmds.Length; i++)
            {
                string cmd = cmds[i].Trim();
                if (cmd.Length < 3) continue;
                char op = cmd[0];
                string[] a = cmd.Substring(2).Split(',');
                if (a.Length == 0) continue;
                Color c = Col(a[0]);

                if (op == 'F')
                {
                    using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r);
                }
                else if (op == 'R' && a.Length >= 5)
                {
                    using (SolidBrush b = new SolidBrush(c))
                        g.FillRectangle(b, new RectangleF(r.X + N(a[1]) * r.Width, r.Y + N(a[2]) * r.Height,
                                                          N(a[3]) * r.Width + 0.4f, N(a[4]) * r.Height + 0.4f));
                }
                else if (op == 'C' && a.Length >= 4)
                {
                    float d = N(a[3]) * r.Height;
                    using (SolidBrush b = new SolidBrush(c))
                        g.FillEllipse(b, r.X + N(a[1]) * r.Width - d / 2f, r.Y + N(a[2]) * r.Height - d / 2f, d, d);
                }
                else if (op == 'O' && a.Length >= 5)
                {
                    float d = N(a[4]) * r.Height;
                    using (Pen p = new Pen(c, Math.Max(1f, N(a[1]) * r.Height)))
                        g.DrawEllipse(p, r.X + N(a[2]) * r.Width - d / 2f, r.Y + N(a[3]) * r.Height - d / 2f, d, d);
                }
                else if (op == 'S' && a.Length >= 4)
                {
                    Star(g, r.X + N(a[1]) * r.Width, r.Y + N(a[2]) * r.Height, N(a[3]) * r.Height, c);
                }
                else if (op == 'L' && a.Length >= 6)
                {
                    using (Pen p = new Pen(c, Math.Max(0.8f, N(a[1]) * r.Height)))
                    {
                        p.StartCap = LineCap.Flat;
                        p.EndCap = LineCap.Flat;
                        g.DrawLine(p, r.X + N(a[2]) * r.Width, r.Y + N(a[3]) * r.Height,
                                      r.X + N(a[4]) * r.Width, r.Y + N(a[5]) * r.Height);
                    }
                }
                else if (op == 'P' && a.Length >= 2)
                {
                    string[] t = a[1].Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length >= 6 && t.Length % 2 == 0)
                    {
                        PointF[] pts = new PointF[t.Length / 2];
                        for (int k = 0; k < pts.Length; k++)
                            pts[k] = new PointF(r.X + N(t[k * 2]) * r.Width, r.Y + N(t[k * 2 + 1]) * r.Height);
                        using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, pts);
                    }
                }
                else if (op == 'G' && a.Length >= 7)
                {
                    int nx = (int)N(a[1]), ny = (int)N(a[2]);
                    float x0 = N(a[3]), y0 = N(a[4]), gw = N(a[5]), gh = N(a[6]);
                    if (nx > 0 && ny > 0)
                    {
                        float sx = gw / nx, sy = gh / ny;
                        float d = Math.Max(0.9f, Math.Min(sx * r.Width, sy * r.Height) * 0.34f);
                        using (SolidBrush b = new SolidBrush(c))
                            for (int row = 0; row < ny; row++)
                            {
                                float shift = (row % 2 == 1) ? sx / 2f : 0f;
                                int cnt = (row % 2 == 1) ? nx - 1 : nx;
                                for (int col = 0; col < cnt; col++)
                                {
                                    float px = r.X + (x0 + shift + (col + 0.5f) * sx) * r.Width;
                                    float py = r.Y + (y0 + (row + 0.5f) * sy) * r.Height;
                                    g.FillEllipse(b, px - d / 2f, py - d / 2f, d, d);
                                }
                            }
                    }
                }
            }
        }

        static void Star(Graphics g, float cx, float cy, float rad, Color c)
        {
            PointF[] pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double ang = -Math.PI / 2 + i * Math.PI / 5;
                float rr = (i % 2 == 0) ? rad : rad * 0.42f;
                pts[i] = new PointF(cx + (float)Math.Cos(ang) * rr, cy + (float)Math.Sin(ang) * rr);
            }
            using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, pts);
        }

        /// <summary>自检用：把所有旗子按格子拼成一张图，看哪一面画歪了。</summary>
        public static void Sheet(string path)
        {
            List<string> codes = Codes();
            int cols = 7, cw = 96, ch = 62, gapX = 20, gapY = 30, pad = 24;
            int rows = (codes.Count + cols - 1) / cols;
            int W = pad * 2 + cols * (cw + gapX) - gapX;
            int H = pad * 2 + rows * (ch + gapY) - gapY + 10 + 320;
            using (Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    Theme.Smooth(g);
                    g.Clear(Color.FromArgb(24, 26, 34));
                    using (Font f = new Font("Consolas", 8.5f))
                    using (SolidBrush bw = new SolidBrush(Color.FromArgb(140, 148, 170)))
                    {
                        for (int i = 0; i < codes.Count; i++)
                        {
                            int cx = pad + (i % cols) * (cw + gapX);
                            int cy = pad + (i / cols) * (ch + gapY);
                            RectangleF r = new RectangleF(cx, cy, cw, ch);
                            Draw(g, r, codes[i]);
                            g.DrawString(codes[i], f, bw, cx + 1, cy + ch + 3);
                        }
                    }

                    // 第二段：界面里真实用的 48×32，右边是同一张放大 4 倍，专门看小尺寸会不会糊
                    string[] small = new string[] { "HK", "MO", "US", "MY", "GB", "AU", "NZ", "CA" };
                    int sy = pad + rows * (ch + gapY) + 26;
                    using (Font fs = new Font("Consolas", 9f))
                    using (SolidBrush bs = new SolidBrush(Color.FromArgb(140, 148, 170)))
                    {
                        g.DrawString("48x32 real size  /  same size x4", fs, bs, pad, sy - 18);
                        for (int i = 0; i < small.Length; i++)
                        {
                            int sx = pad + (i % 4) * 200;
                            int yy = sy + (i / 4) * 140;
                            using (Bitmap t = new Bitmap(48, 32, PixelFormat.Format32bppArgb))
                            {
                                using (Graphics tg = Graphics.FromImage(t))
                                {
                                    tg.Clear(Color.FromArgb(24, 26, 34));
                                    Draw(tg, new RectangleF(0, 0, 48, 32), small[i]);
                                }
                                g.DrawImage(t, sx, yy, 48, 32);
                                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                                g.PixelOffsetMode = PixelOffsetMode.Half;
                                g.DrawImage(t, sx + 56, yy, 144, 96);
                                g.PixelOffsetMode = PixelOffsetMode.None;
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.DrawString(small[i], fs, bs, sx, yy + 100);
                            }
                        }
                    }
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }
}
