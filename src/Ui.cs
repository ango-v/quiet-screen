using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>DPI 缩放（系统级 DPI 感知，单一缩放系数）。</summary>
    static class Dpi
    {
        public static float S = 1f;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        public static void Init()
        {
            try { SetProcessDPIAware(); } catch { }
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    S = g.DpiX / 96f;
            }
            catch { S = 1f; }
            if (S < 1f) S = 1f;
            if (S > 3f) S = 3f;
        }

        public static float F(float v) { return v * S; }
        public static int I(float v) { return (int)Math.Round(v * S); }
    }

    /// <summary>配色 / 字体 / 绘制原语。</summary>
    static class Theme
    {
        /// <summary>0 = 日间，1 = 深夜模式（用于平滑过渡）。</summary>
        public static float Night;

        static Color N(Color day, Color night) { return Mix(day, night, Night); }

        // 主色调：水墨蓝紫（黑屏模式）/ 暖橙红（关机模式）
        // 深夜模式不改色相，只是把底色压到深紫墨、把中性灰偏紫，保持同一套品牌色
        public static Color Ink { get { return N(Color.FromArgb(18, 19, 24), Color.FromArgb(247, 246, 252)); } }
        public static Color Ink2 { get { return N(Color.FromArgb(124, 127, 138), Color.FromArgb(168, 163, 190)); } }
        public static Color Ink3 { get { return N(Color.FromArgb(174, 176, 187), Color.FromArgb(124, 118, 148)); } }
        public static Color Hair { get { return N(Color.FromArgb(14, 16, 20, 30), Color.FromArgb(26, 255, 255, 255)); } }
        public static Color Track { get { return N(Color.FromArgb(233, 234, 241), Color.FromArgb(54, 49, 74)); } }
        public static Color Card { get { return N(Color.White, Color.FromArgb(36, 32, 52)); } }
        public static Color Pill { get { return N(Color.FromArgb(244, 245, 250), Color.FromArgb(51, 46, 70)); } }
        public static Color Thumb { get { return N(Color.White, Color.FromArgb(108, 102, 140)); } }
        public static Color SwitchOff { get { return N(Color.FromArgb(226, 227, 234), Color.FromArgb(80, 74, 104)); } }
        public static Color Idle { get { return N(Color.FromArgb(241, 242, 247), Color.FromArgb(53, 48, 72)); } }

        /// <summary>悬停底色（日间压暗、深夜提亮）。</summary>
        public static Color Overlay(int a) { return N(Color.FromArgb(a, 0, 0, 0), Color.FromArgb((int)(a * 1.45f), 255, 255, 255)); }

        public static readonly Color Indigo1 = Color.FromArgb(96, 112, 255);
        public static readonly Color Indigo2 = Color.FromArgb(150, 96, 250);
        public static readonly Color Amber1 = Color.FromArgb(255, 152, 86);
        public static readonly Color Amber2 = Color.FromArgb(255, 68, 62);
        public static readonly Color Red = Color.FromArgb(255, 59, 48);
        public static readonly Color Green = Color.FromArgb(52, 199, 89);

        public static Color Bg1 { get { return N(Color.FromArgb(253, 253, 255), Color.FromArgb(26, 23, 40)); } }
        public static Color Bg2 { get { return N(Color.FromArgb(238, 240, 247), Color.FromArgb(13, 11, 22)); } }

        public static Font fTitle, fSub, fSeg, fSegOn, fUnit, fHint, fToggle, fBtn, fStatus, fSmall, fTiny;
        public static Font w0, w1, w2, wEdit;

        public static void Init()
        {
            fTitle = Cjk(20.5f, true);
            fSub = Cjk(9.5f, false);
            fSeg = Cjk(14f, false);
            fSegOn = Cjk(14f, true);
            fUnit = Cjk(12.5f, false);
            fHint = Cjk(11.5f, false);
            fToggle = Cjk(13.5f, false);
            fBtn = Cjk(15.5f, true);
            fStatus = Cjk(11.5f, false);
            fSmall = Cjk(10.5f, false);
            fTiny = Cjk(9.5f, false);

            w0 = Num(37f);
            w1 = Num(27f);
            w2 = Num(21f);
            wEdit = Num(37f);
        }

        static string Pick(string a, string b)
        {
            try { using (FontFamily f = new FontFamily(a)) { return a; } }
            catch { return b; }
        }

        static readonly string CjkFamily = Pick("Microsoft YaHei UI", "Microsoft YaHei");
        static readonly string NumFamily = Pick("Segoe UI Semibold", "Segoe UI");

        public static Font Cjk(float px, bool bold)
        {
            return new Font(CjkFamily, px * Dpi.S, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        public static Font Num(float px)
        {
            return new Font(NumFamily, px * Dpi.S, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        static readonly string NumLightFamily = Pick("Segoe UI Light", "Segoe UI");

        /// <summary>细体数字：大号主数值用，笔画轻，跟粗体标签拉开层次。</summary>
        public static Font NumLight(float px)
        {
            return new Font(NumLightFamily, px * Dpi.S, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        // ---------------- 绘制原语 ----------------

        public static void Smooth(Graphics g)
        {
            // 只留真正需要的抗锯齿。CompositingQuality.HighQuality / PixelOffsetMode.HighQuality /
            // InterpolationMode.HighQualityBicubic 在纯矢量绘制里全是白花钱（实测一帧 30ms → 10ms 量级）。
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingQuality = CompositingQuality.Default;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) { p.AddRectangle(r); return p; }
            float d = rad * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d < 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            using (GraphicsPath p = Round(r, rad))
            using (Pen pen = new Pen(c, w))
            {
                pen.Alignment = PenAlignment.Inset;
                g.DrawPath(pen, p);
            }
        }

        /// <summary>柔和投影（多层叠加模拟高斯扩散）。3 层足够，5 层肉眼分辨不出却贵一倍。</summary>
        /// <summary>动画帧省钱开关：投影只画最内一层。0.3 秒的过渡里三层还是单层看不出来，
        /// 但每层都是几百像素宽的一次圆角填充，三层加起来能吃掉 2~3ms。</summary>
        public static bool FastPaint;

        public static void Shadow(Graphics g, RectangleF r, float rad, int alpha, float dy)
        {
            for (int i = FastPaint ? 1 : 3; i >= 1; i--)
            {
                float e = i * 2.4f * Dpi.S;
                RectangleF rr = new RectangleF(r.X - e, r.Y - e + dy, r.Width + e * 2f, r.Height + e * 2f);
                int a = (int)(alpha / (i * 1.5f));
                if (a <= 0) continue;
                using (GraphicsPath p = Round(rr, rad + e))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, 8, 10, 24)))
                    g.FillPath(b, p);
            }
        }

        // PathGradientBrush 在大半径下极慢（420px 一枚就要 2~3ms），而光晕内容跟位置无关、只跟
        // 尺寸/颜色/强度有关。所以按这四项缓存成位图，之后每帧只做一次整数贴图。
        [ThreadStatic] static System.Collections.Generic.Dictionary<string, Bitmap> glowCache;

        public static void GlowFast(Graphics g, RectangleF r, Color c, int alpha)
        {
            int w = Math.Max(2, (int)Math.Round(r.Width)), h = Math.Max(2, (int)Math.Round(r.Height));
            string key = w + "x" + h + "|" + c.ToArgb() + "|" + alpha;
            if (glowCache == null) glowCache = new System.Collections.Generic.Dictionary<string, Bitmap>();
            Bitmap b;
            if (!glowCache.TryGetValue(key, out b))
            {
                b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics gg = Graphics.FromImage(b))
                {
                    gg.SmoothingMode = SmoothingMode.AntiAlias;
                    Glow(gg, new RectangleF(0, 0, w, h), c, alpha);
                }
                if (glowCache.Count > 12)
                    foreach (Bitmap v in glowCache.Values) v.Dispose();
                if (glowCache.Count > 12) glowCache.Clear();
                glowCache[key] = b;
            }
            g.DrawImageUnscaled(b, (int)Math.Round(r.X), (int)Math.Round(r.Y));
        }

        /// <summary>径向柔光。</summary>
        public static void Glow(Graphics g, RectangleF r, Color c, int alpha)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(r);
                using (PathGradientBrush br = new PathGradientBrush(p))
                {
                    br.CenterColor = Color.FromArgb(alpha, c);
                    br.SurroundColors = new Color[] { Color.FromArgb(0, c) };
                    br.CenterPoint = new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f);
                    g.FillPath(br, p);
                }
            }
        }

        // StringFormat 是 GDI+ 句柄对象，每帧每段文字新建一次会明显拖慢绘制。
        // 按 (水平对齐, 垂直对齐) 缓存 9 个，一线程一份（遮罩线程也会用到）。
        [ThreadStatic] static StringFormat[] sfCache;

        static StringFormat Sf(StringAlignment ha, StringAlignment va)
        {
            if (sfCache == null) sfCache = new StringFormat[9];
            int k = (int)ha * 3 + (int)va;
            StringFormat f = sfCache[k];
            if (f == null)
            {
                f = new StringFormat(StringFormat.GenericTypographic);
                f.Alignment = ha;
                f.LineAlignment = va;
                f.FormatFlags |= StringFormatFlags.NoWrap;
                f.FormatFlags |= StringFormatFlags.NoClip;
                sfCache[k] = f;
            }
            return f;
        }

        public static void Text(Graphics g, string s, Font f, Color c, RectangleF r,
                                StringAlignment ha, StringAlignment va)
        {
            using (SolidBrush b = new SolidBrush(c))
                g.DrawString(s, f, b, r, Sf(ha, va));
        }

        public static void TextC(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            Text(g, s, f, c, r, StringAlignment.Center, StringAlignment.Center);
        }

        /// <summary>带字距的英文小标题宽度。</summary>
        public static float TrackWidth(Graphics g, string s, Font f, float tracking)
        {
            float total = 0f;
            for (int i = 0; i < s.Length; i++)
                total += g.MeasureString(s[i].ToString(), f, 1000, StringFormat.GenericTypographic).Width + tracking;
            return total - (s.Length > 0 ? tracking : 0f);
        }

        /// <summary>带字距的英文小标题（左对齐，x 为起点）。</summary>
        public static void TextTrackedAt(Graphics g, string s, Font f, Color c, float x, float y, float tracking)
        {
            using (SolidBrush b = new SolidBrush(c))
            {
                for (int i = 0; i < s.Length; i++)
                {
                    string ch = s[i].ToString();
                    g.DrawString(ch, f, b, x, y, StringFormat.GenericTypographic);
                    x += g.MeasureString(ch, f, 1000, StringFormat.GenericTypographic).Width + tracking;
                }
            }
        }

        /// <summary>带字距的英文小标题（居中）。</summary>
        public static void TextTracked(Graphics g, string s, Font f, Color c, RectangleF r, float tracking)
        {
            float total = TrackWidth(g, s, f, tracking) + tracking;
            TextTrackedAt(g, s, f, c, r.X + (r.Width - total) / 2f, r.Y, tracking);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f; if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static Color Alpha(Color c, int a)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B);
        }

        /// <summary>月牙路径：A 圆减去 B 圆（B 圆心 = A 圆心 + (ox,oy)*r，半径 r*r2）。</summary>
        public static GraphicsPath MoonPath(RectangleF box, float ox, float oy, float r2)
        {
            float r = box.Width / 2f;
            float cx = box.X + r, cy = box.Y + r;
            float bx = cx + ox * r, by = cy + oy * r;
            float rr2 = r * r2;
            float dx = bx - cx, dy = by - cy;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);

            GraphicsPath p = new GraphicsPath();
            if (d >= r + rr2 || d <= Math.Abs(r - rr2)) { p.AddEllipse(box); return p; }

            float a = (r * r - rr2 * rr2 + d * d) / (2f * d);
            float h = (float)Math.Sqrt(Math.Max(0f, r * r - a * a));
            float phi = (float)(Math.Atan2(dy, dx) * 180.0 / Math.PI);
            float th = (float)(Math.Atan2(h, a) * 180.0 / Math.PI);
            float psi = (float)(Math.Atan2(h, d - a) * 180.0 / Math.PI);

            p.AddArc(box, phi + th, 360f - 2f * th);
            RectangleF box2 = new RectangleF(bx - rr2, by - rr2, rr2 * 2, rr2 * 2);
            p.AddArc(box2, phi + 180f + psi, -2f * psi);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>七段数码管绘制（数码管风格 + 熄灭段微光 + 发光晕）。</summary>
    static class Seg7
    {
        // 每个数字点亮的段： a b c d e f g
        static readonly string[] Map = {
            "abcdef", "bc", "abged", "abgcd", "fgbc", "afgcd", "afgecd", "abc", "abcdefg", "abcdfg"
        };

        static bool On(int digit, char seg)
        {
            return Map[digit].IndexOf(seg) >= 0;
        }

        /// <summary>在矩形内绘制一段数码管文本，如 "01:23:45"。</summary>
        public static void Draw(Graphics g, string text, RectangleF area, Color color, bool colonOn)
        {
            int digits = 0;
            for (int i = 0; i < text.Length; i++) if (char.IsDigit(text[i])) digits++;
            int colons = 0;
            for (int i = 0; i < text.Length; i++) if (text[i] == ':') colons++;
            if (digits == 0) return;

            float h = area.Height;
            float dw = h * 0.52f;          // 单字宽
            float gap = h * 0.20f;         // 字间距
            float cgap = h * 0.30f;        // 冒号两侧间距
            float totalW = digits * dw + (digits - 1) * gap + colons * (cgap * 2f + dw * 0.22f);
            float x = area.X + (area.Width - totalW) / 2f;
            float y = area.Y;

            Color dim = Theme.Alpha(color, 11);
            Color halo1 = Theme.Alpha(color, 14);
            Color halo2 = Theme.Alpha(color, 26);

            int di = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ':')
                {
                    float cx = x + cgap + dw * 0.11f;
                    float r = h * 0.048f;
                    using (SolidBrush b = new SolidBrush(colonOn ? color : Theme.Alpha(color, 34)))
                    {
                        g.FillEllipse(b, cx - r, y + h * 0.30f - r, r * 2, r * 2);
                        g.FillEllipse(b, cx - r, y + h * 0.70f - r, r * 2, r * 2);
                    }
                    x += cgap * 2f + dw * 0.22f;
                    continue;
                }
                int d = ch - '0';
                if (d < 0 || d > 9) continue;
                DrawDigit(g, d, new RectangleF(x, y, dw, h), color, dim, halo1, halo2);
                x += dw;
                if (di < digits - 1) x += gap;
                di++;
            }
        }

        static void DrawDigit(Graphics g, int d, RectangleF r, Color on, Color dim, Color halo1, Color halo2)
        {
            float t = r.Height * 0.085f;          // 段厚
            float x0 = r.X, y0 = r.Y, w = r.Width, h = r.Height;
            float x1 = x0 + w, y1 = y0 + h;
            float inset = t * 0.20f;

            RectangleF[] seg = new RectangleF[7];
            // a 上
            seg[0] = new RectangleF(x0 + inset, y0, w - inset * 2, t);
            // b 右上
            seg[1] = new RectangleF(x1 - t, y0 + inset, t, (h - t) / 2f - inset);
            // c 右下
            seg[2] = new RectangleF(x1 - t, y0 + h / 2f + inset, t, (h - t) / 2f - inset);
            // d 下
            seg[3] = new RectangleF(x0 + inset, y1 - t, w - inset * 2, t);
            // e 左下
            seg[4] = new RectangleF(x0, y0 + h / 2f + inset, t, (h - t) / 2f - inset);
            // f 左上
            seg[5] = new RectangleF(x0, y0 + inset, t, (h - t) / 2f - inset);
            // g 中
            seg[6] = new RectangleF(x0 + inset, y0 + h / 2f - t / 2f, w - inset * 2, t);

            string names = "abcdefg";
            for (int i = 0; i < 7; i++)
            {
                float rad = t * 0.5f;
                bool lit = On(d, names[i]);
                if (!lit)
                {
                    using (GraphicsPath p = Theme.Round(seg[i], rad))
                    using (SolidBrush b = new SolidBrush(dim))
                        g.FillPath(b, p);
                    continue;
                }
                // 外发光（两圈）
                using (GraphicsPath p = Theme.Round(seg[i], rad))
                using (Pen pen = new Pen(halo1, t * 0.85f))
                    g.DrawPath(pen, p);
                using (GraphicsPath p = Theme.Round(seg[i], rad))
                using (Pen pen = new Pen(halo2, t * 0.32f))
                    g.DrawPath(pen, p);
                using (GraphicsPath p = Theme.Round(seg[i], rad))
                using (SolidBrush b = new SolidBrush(on))
                    g.FillPath(b, p);
            }
        }
    }
}



