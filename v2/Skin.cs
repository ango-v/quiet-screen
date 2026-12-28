using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>一套皮肤调色板。</summary>
    struct Pal
    {
        public Color P1, P2, Sel, Page, Bg1, Bg2, Card, Rail, Track, Pill, Glass;
    }

    /// <summary>
    /// v2 主题令牌：5 套皮肤 × 日/夜。颜色全部由这里给出，页面只引用 var。
    /// 命名与设计稿一致，方便对照。
    /// </summary>
    static class Skin
    {
        public static string Name = "purple";
        public static float Night;     // 0 日间 / 1 深夜，支持插值

        static readonly Dictionary<string, Pal> Day = new Dictionary<string, Pal>();
        static readonly Dictionary<string, Pal> NightPal = new Dictionary<string, Pal>();

        static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }

        static Pal Make(Color p1, Color p2, Color sel, Color page, Color bg1, Color bg2,
                        Color card, Color rail, Color track, Color pill, Color glass)
        {
            Pal p = new Pal();
            p.P1 = p1; p.P2 = p2; p.Sel = sel; p.Page = page; p.Bg1 = bg1; p.Bg2 = bg2;
            p.Card = card; p.Rail = rail; p.Track = track; p.Pill = pill; p.Glass = glass;
            return p;
        }

        public static void Init()
        {
            Day.Clear(); NightPal.Clear();

            Day["purple"] = Make(C(96, 112, 255), C(150, 96, 250), Color.FromArgb(26, 96, 112, 255),
                C(238, 240, 246), C(253, 253, 255), C(239, 241, 248),
                C(255, 255, 255), Color.FromArgb(168, 255, 255, 255), C(237, 238, 245), C(244, 245, 250),
                Color.FromArgb(232, 255, 255, 255));

            Day["orange"] = Make(C(255, 154, 94), C(255, 90, 60), Color.FromArgb(34, 255, 154, 94),
                C(245, 243, 240), C(253, 252, 251), C(246, 243, 240),
                C(255, 255, 255), Color.FromArgb(176, 253, 252, 251), C(238, 235, 232), C(249, 247, 244),
                Color.FromArgb(234, 253, 252, 250));

            Day["green"] = Make(C(55, 201, 160), C(42, 158, 134), Color.FromArgb(32, 55, 201, 160),
                C(240, 244, 242), C(252, 254, 253), C(241, 246, 244),
                C(255, 255, 255), Color.FromArgb(172, 250, 254, 252), C(235, 240, 238), C(245, 249, 247),
                Color.FromArgb(234, 250, 254, 252));

            Day["blue"] = Make(C(75, 140, 255), C(63, 198, 240), Color.FromArgb(32, 75, 140, 255),
                C(233, 239, 248), C(252, 253, 255), C(233, 241, 251),
                C(253, 254, 255), Color.FromArgb(168, 248, 252, 255), C(229, 237, 247), C(240, 246, 253),
                Color.FromArgb(234, 247, 252, 255));

            Day["pink"] = Make(C(255, 126, 179), C(255, 90, 138), Color.FromArgb(34, 255, 126, 179),
                C(245, 241, 244), C(253, 252, 253), C(247, 241, 245),
                C(255, 255, 255), Color.FromArgb(174, 252, 251, 252), C(238, 234, 238), C(250, 246, 249),
                Color.FromArgb(234, 252, 250, 252));

            NightPal["purple"] = Make(C(123, 132, 255), C(169, 108, 255), Color.FromArgb(52, 150, 96, 250),
                C(8, 7, 12), C(33, 28, 51), C(13, 11, 22),
                C(36, 32, 52), Color.FromArgb(12, 255, 255, 255), C(51, 47, 73), C(44, 40, 64),
                Color.FromArgb(184, 30, 26, 44));

            NightPal["orange"] = Make(C(255, 169, 110), C(255, 106, 74), Color.FromArgb(58, 255, 169, 110),
                C(9, 7, 5), C(44, 34, 26), C(19, 13, 9),
                C(42, 36, 29), Color.FromArgb(12, 255, 255, 255), C(58, 49, 40), C(51, 43, 34),
                Color.FromArgb(186, 42, 33, 25));

            NightPal["green"] = Make(C(75, 216, 176), C(51, 172, 146), Color.FromArgb(56, 75, 216, 176),
                C(5, 9, 7), C(26, 42, 36), C(10, 18, 16),
                C(30, 46, 40), Color.FromArgb(12, 255, 255, 255), C(44, 62, 54), C(38, 51, 45),
                Color.FromArgb(186, 26, 40, 34));

            NightPal["blue"] = Make(C(107, 160, 255), C(84, 210, 245), Color.FromArgb(58, 107, 160, 255),
                C(4, 7, 12), C(23, 34, 58), C(9, 14, 23),
                C(27, 39, 64), Color.FromArgb(12, 255, 255, 255), C(42, 58, 85), C(34, 49, 74),
                Color.FromArgb(186, 24, 34, 54));

            NightPal["pink"] = Make(C(255, 146, 191), C(255, 112, 152), Color.FromArgb(58, 255, 146, 191),
                C(9, 6, 8), C(42, 27, 38), C(17, 10, 15),
                C(44, 31, 42), Color.FromArgb(12, 255, 255, 255), C(62, 44, 57), C(51, 37, 47),
                Color.FromArgb(188, 42, 28, 38));

            BuildCustom(CustomA, CustomB);
        }

        // ---------- 自定义配色 ----------
        public static Color CustomA = Color.FromArgb(96, 112, 255);
        public static Color CustomB = Color.FromArgb(150, 96, 250);

        static void BuildCustom(Color a, Color b)
        {
            Day["custom"] = Make(a, b, Color.FromArgb(26, a),
                MixC(a, Color.White, 0.94f), MixC(a, Color.White, 0.975f), MixC(a, Color.White, 0.93f),
                Color.White, Color.FromArgb(168, 255, 255, 255), MixC(a, Color.White, 0.90f),
                MixC(a, Color.White, 0.96f), Color.FromArgb(232, 255, 255, 255));

            NightPal["custom"] = Make(MixC(a, Color.White, 0.18f), MixC(b, Color.White, 0.16f),
                Color.FromArgb(54, a),
                MixC(a, Color.Black, 0.94f), MixC(a, Color.Black, 0.80f), MixC(a, Color.Black, 0.95f),
                MixC(a, Color.Black, 0.84f), Color.FromArgb(12, 255, 255, 255),
                MixC(a, Color.Black, 0.74f), MixC(a, Color.Black, 0.80f),
                Color.FromArgb(190, MixC(a, Color.Black, 0.82f)));
        }

        static Color MixC(Color x, Color y, float t)
        {
            return Theme.Mix(x, y, t);
        }

        public static void SetCustom(Color a, Color b)
        {
            CustomA = a; CustomB = b;
            BuildCustom(a, b);
            Name = "custom";
        }

        public static void SetSkin(string s)
        {
            if (string.IsNullOrEmpty(s)) s = "purple";
            if (!Day.ContainsKey(s)) s = "purple";
            Name = s;
        }

        /// <summary>给设置页的主题缩略图取色：底色、卡片色、强调色。</summary>
        public static void Preview(string key, out Color p1, out Color bg, out Color card)
        {
            if (string.IsNullOrEmpty(key)) key = "purple";
            Pal a, b;
            if (!Day.TryGetValue(key, out a)) a = Day["purple"];
            if (!NightPal.TryGetValue(key, out b)) b = NightPal["purple"];
            p1 = Theme.Mix(a.P1, b.P1, Night);
            // 缩略图的底色掺一点主色，五套主题才一眼分得开；纯用页面底色全是浅灰。
            bg = Theme.Mix(Theme.Mix(a.Page, b.Page, Night), p1, Night > .5f ? 0.16f : 0.10f);
            card = Theme.Mix(a.Card, b.Card, Night);
        }

        public static void SetNight(bool on)
        {
            AppState.Night = on;
            Night = on ? 1f : 0f;
            Theme.Night = Night;
        }

        static Pal Cur()
        {
            Pal a = Day.ContainsKey(Name) ? Day[Name] : Day["purple"];
            Pal b = NightPal.ContainsKey(Name) ? NightPal[Name] : NightPal["purple"];
            if (Night <= 0.001f) return a;
            if (Night >= 0.999f) return b;
            Pal m = new Pal();
            m.P1 = Theme.Mix(a.P1, b.P1, Night);
            m.P2 = Theme.Mix(a.P2, b.P2, Night);
            m.Sel = Theme.Mix(a.Sel, b.Sel, Night);
            m.Page = Theme.Mix(a.Page, b.Page, Night);
            m.Bg1 = Theme.Mix(a.Bg1, b.Bg1, Night);
            m.Bg2 = Theme.Mix(a.Bg2, b.Bg2, Night);
            m.Card = Theme.Mix(a.Card, b.Card, Night);
            m.Rail = Theme.Mix(a.Rail, b.Rail, Night);
            m.Track = Theme.Mix(a.Track, b.Track, Night);
            m.Pill = Theme.Mix(a.Pill, b.Pill, Night);
            m.Glass = Theme.Mix(a.Glass, b.Glass, Night);
            return m;
        }

        // ---------- 令牌 ----------
        public static Color P1 { get { return Cur().P1; } }
        public static Color P2 { get { return Cur().P2; } }
        public static Color Sel { get { return Cur().Sel; } }
        public static Color Page { get { return Cur().Page; } }
        public static Color Bg1 { get { return Cur().Bg1; } }
        public static Color Bg2 { get { return Cur().Bg2; } }
        public static Color Card { get { return Cur().Card; } }
        public static Color Rail { get { return Cur().Rail; } }
        public static Color Track { get { return Cur().Track; } }
        public static Color Pill { get { return Cur().Pill; } }
        public static Color Glass { get { return Cur().Glass; } }

        public static Color Ink { get { return Theme.Mix(C(18, 19, 26), C(247, 246, 252), Night); } }
        public static Color Ink2 { get { return Theme.Mix(C(124, 127, 138), C(168, 163, 190), Night); } }
        public static Color Ink3 { get { return Theme.Mix(C(148, 145, 165), C(124, 118, 148), Night); } }
        public static Color Hair { get { return Theme.Mix(Color.FromArgb(16, 14, 16, 20), Color.FromArgb(28, 255, 255, 255), Night); } }
        public static Color Thumb { get { return Theme.Mix(Color.White, C(108, 102, 140), Night); } }
        public static Color Shade { get { return Theme.Mix(Color.FromArgb(10, 8, 10, 24), Color.FromArgb(90, 0, 0, 0), Night); } }

        public static Color Amber { get { return Color.FromArgb(255, 140, 75); } }
        public static Color Amber2 { get { return Color.FromArgb(255, 82, 54); } }
        public static Color Red { get { return C(255, 59, 48); } }
        public static Color Green { get { return C(52, 199, 89); } }
        public static Color Ok { get { return Night > .5f ? C(95, 224, 190) : C(42, 158, 134); } }

        /// <summary>关机模式下定时页用暖橙（只影响定时页内部）。</summary>
        public static Color Acc1
        {
            get
            {
                if (AppState.Mode == 1) return Night > .5f ? C(255, 160, 103) : C(255, 140, 75);
                return P1;
            }
        }

        public static Color Acc2
        {
            get
            {
                if (AppState.Mode == 1) return Night > .5f ? C(255, 98, 66) : C(255, 82, 54);
                return P2;
            }
        }

        public static Color AccSel
        {
            get
            {
                if (AppState.Mode == 1) return Color.FromArgb(Night > .5f ? 54 : 30, Acc1);
                return Sel;
            }
        }

        // ---------- 字体（px 阶梯，跟随 DPI） ----------
        // 字体对象必须缓存：定时页滚轮一帧要 20 多个不同字号实例，
        // 每次 new Font 都走一次字体族查找 + GDI+ 句柄分配，是「拖动一卡一卡」的主因。
        static readonly System.Collections.Generic.Dictionary<string, Font> fontCache =
            new System.Collections.Generic.Dictionary<string, Font>();

        static Font CachedFont(float px, int kind)
        {
            string key = Dpi.S.ToString("0.###") + "|" + kind + "|" + px.ToString("0.###");
            Font f;
            if (fontCache.TryGetValue(key, out f)) return f;
            if (kind == 0) f = Theme.Cjk(px, false);
            else if (kind == 1) f = Theme.Cjk(px, true);
            else if (kind == 2) f = Theme.Num(px);
            else if (kind == 4) f = Theme.NumLight(px);
            else f = new Font("Segoe UI Semibold", px * Dpi.S, FontStyle.Bold, GraphicsUnit.Pixel);
            fontCache[key] = f;
            return f;
        }

        public static Font F(float px) { return CachedFont(px, 0); }
        public static Font FB(float px) { return CachedFont(px, 1); }
        public static Font Num(float px) { return CachedFont(px, 2); }
        public static Font NumB(float px) { return CachedFont(px, 3); }
        public static Font NumL(float px) { return CachedFont(px, 4); }

        // ---------- 绘制辅助 ----------
        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            Theme.Fill(g, r, rad, c);
        }

        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            Theme.Stroke(g, r, rad, c, w);
        }

        /// <summary>玻璃卡：半透明底 + 细边。</summary>
        public static void GlassCard(Graphics g, RectangleF r, float rad)
        {
            Theme.Fill(g, r, rad, Glass);
            Theme.Stroke(g, r, rad, Hair, 1f);
        }

        public static void CardBox(Graphics g, RectangleF r, float rad)
        {
            // 阴影只负责「浮起来一点点」，边界交给一根看得见的细线：
            // 只靠淡阴影，白卡在浅底上会糊成一片；只靠线又太硬。
            Theme.Shadow(g, r, rad, Night > .5f ? 42 : 20, Dpi.F(2.5f));
            Theme.Fill(g, r, rad, Card);
            Theme.Stroke(g, r, rad, Night > .5f
                ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(24, 17, 20, 34), 1f);
        }

        // 这四个是整窗文本的**唯一**出口，顺手把「字符串 + 矩形」登记给 Select，
        // 全窗口的鼠标扫选复制就自动有了，页面代码一行都不用改。
        public static void Text(Graphics g, string s, Font f, Color c, RectangleF r,
                                StringAlignment ha, StringAlignment va)
        {
            TextSelect.Add(s, f, r, ha);
            Theme.Text(g, s, f, c, r, ha, va);
        }

        public static void TextL(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            TextSelect.Add(s, f, r, StringAlignment.Near);
            Theme.Text(g, s, f, c, r, StringAlignment.Near, StringAlignment.Center);
        }

        public static void TextR(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            TextSelect.Add(s, f, r, StringAlignment.Far);
            Theme.Text(g, s, f, c, r, StringAlignment.Far, StringAlignment.Center);
        }

        public static void TextC(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            TextSelect.Add(s, f, r, StringAlignment.Center);
            Theme.Text(g, s, f, c, r, StringAlignment.Center, StringAlignment.Center);
        }

        /// <summary>开关（38×22）。</summary>
        public static void Toggle(Graphics g, RectangleF r, bool on)
        {
            float rad = r.Height / 2f;
            if (on)
            {
                using (GraphicsPath p = Theme.Round(r, rad))
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new RectangleF(r.X, r.Y, Math.Max(r.Width, 2), Math.Max(r.Height, 2)), P1, P2, 0f))
                    g.FillPath(b, p);
            }
            else
            {
                // 关闭态跟主题的 Track 走：以前深夜下写死一个紫灰，橙/绿主题里都是错的色
                Theme.Fill(g, r, rad, Night > .5f ? Track : C(226, 227, 234));
            }
            float d = r.Height - Dpi.F(4);
            float x = on ? r.Right - d - Dpi.F(2) : r.X + Dpi.F(2);
            using (SolidBrush b = new SolidBrush(on ? Color.White : Thumb))
                g.FillEllipse(b, x, r.Y + Dpi.F(2), d, d);
        }

        /// <summary>细进度条。</summary>
        public static void Progress(Graphics g, RectangleF r, float pct, Color c)
        {
            Theme.Fill(g, r, r.Height / 2f, Track);
            if (pct <= 0f) return;
            float w = r.Width * Math.Max(0f, Math.Min(1f, pct));
            if (w < 1f) w = 1f;
            Theme.Fill(g, new RectangleF(r.X, r.Y, w, r.Height), r.Height / 2f, c);
        }

        /// <summary>面积曲线：data 为 0..1 的比例序列，从右往左时间增长。</summary>
        public static void Spark(Graphics g, RectangleF r, float[] data, Color c, bool fill, bool dot)
        {
            if (data == null || data.Length < 2) return;
            int n = data.Length;
            float max = 0.0001f;
            for (int i = 0; i < n; i++) if (data[i] > max) max = data[i];
            if (max < 1f) max = 1f;

            PointF[] pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float x = r.X + r.Width * i / (float)(n - 1);
                float y = r.Bottom - (r.Height - Dpi.F(4)) * (data[i] / max);
                pts[i] = new PointF(x, y);
            }

            if (fill)
            {
                GraphicsPath area = new GraphicsPath();
                area.AddLines(pts);
                area.AddLine(pts[n - 1].X, r.Bottom, pts[0].X, r.Bottom);
                area.CloseFigure();
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new RectangleF(r.X, r.Y, Math.Max(r.Width, 2), Math.Max(r.Height, 2)),
                    Theme.Alpha(c, 70), Theme.Alpha(c, 0), 90f))
                    g.FillPath(b, area);
                area.Dispose();
            }

            using (Pen pen = new Pen(c, Dpi.F(2f)))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, pts);
            }

            if (dot)
            {
                float rr = Dpi.F(3.4f);
                using (SolidBrush wb = new SolidBrush(Card))
                    g.FillEllipse(wb, pts[n - 1].X - rr - Dpi.F(1.4f), pts[n - 1].Y - rr - Dpi.F(1.4f),
                                  rr * 2 + Dpi.F(2.8f), rr * 2 + Dpi.F(2.8f));
                using (SolidBrush b = new SolidBrush(c))
                    g.FillEllipse(b, pts[n - 1].X - rr, pts[n - 1].Y - rr, rr * 2, rr * 2);
            }
        }

        /// <summary>圆点选择器（radio）。</summary>
        public static void Radio(Graphics g, RectangleF r, bool on)
        {
            float w = Dpi.F(1.6f);
            using (Pen p = new Pen(on ? P1 : Track, w))
                g.DrawEllipse(p, r);
            if (on)
            {
                float pad = Dpi.F(3.4f);
                using (SolidBrush b = new SolidBrush(P1))
                    g.FillEllipse(b, r.X + pad, r.Y + pad, r.Width - pad * 2, r.Height - pad * 2);
            }
        }

        /// <summary>小胶囊标签。</summary>
        public static void Chip(Graphics g, string s, Font f, Color fg, Color bg, RectangleF r)
        {
            Theme.Fill(g, r, r.Height / 2f, bg);
            TextC(g, s, f, fg, r);
        }

        /// <summary>分段控件。running 不为空时，对应分段文字后面点一颗主题色小圆点（表示那边有倒计时在跑）。</summary>
        public static void Seg(Graphics g, RectangleF r, string[] items, int sel, bool orangeTheme, bool[] running = null)
        {
            Theme.Fill(g, r, r.Height / 2f, Night > .5f ? C(46, 42, 62) : C(236, 237, 244));
            float w = r.Width / items.Length;
            RectangleF th = new RectangleF(r.X + w * sel + Dpi.F(2), r.Y + Dpi.F(2),
                                           w - Dpi.F(4), r.Height - Dpi.F(4));
            Theme.Shadow(g, th, th.Height / 2f, 30, Dpi.F(1));
            Theme.Fill(g, th, th.Height / 2f, Night > .5f ? C(60, 55, 78) : Color.White);
            for (int i = 0; i < items.Length; i++)
            {
                RectangleF tr = new RectangleF(r.X + w * i, r.Y, w, r.Height);
                Color c = i == sel ? (orangeTheme ? Acc1 : Ink) : Ink2;
                Font f = i == sel ? FB(13f) : F(13f);
                TextC(g, items[i], f, c, tr);
                if (running != null && i < running.Length && running[i])
                {
                    SizeF sz = g.MeasureString(items[i], f, 400, StringFormat.GenericTypographic);
                    float d = Dpi.F(4.5f);
                    float dx = tr.X + tr.Width / 2f + sz.Width / 2f + Dpi.F(4);
                    using (SolidBrush b = new SolidBrush(Acc1))
                        g.FillEllipse(b, dx, tr.Y + tr.Height / 2f - d / 2f, d, d);
                }
            }
        }
    }
}
