using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace QuietScreen
{
    /// <summary>程序图标（与界面内的 App 图标同一套矢量画法）。</summary>
    static class IconFactory
    {
        public static Bitmap Render(int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                Theme.Smooth(g);
                g.Clear(Color.Transparent);

                DrawPlate(g, new RectangleF(0, 0, size, size));
                DrawGlyph(g, new RectangleF(0, 0, size, size),
                          Color.FromArgb(253, 252, 248), Color.FromArgb(232, 227, 250));
            }
            return bmp;
        }

        /// <summary>紫色圆角牌面。exe 图标和界面品牌方块共用，保证同一块牌子。</summary>
        public static void DrawPlate(Graphics g, RectangleF box)
        {
            DrawPlate(g, box, Color.FromArgb(94, 102, 252), Color.FromArgb(160, 92, 246));
        }

        /// <summary>同一块牌子，颜色可选：界面里的品牌方块跟当前主题走，不再固定紫。</summary>
        public static void DrawPlate(Graphics g, RectangleF box, Color a, Color b)
        {
            float ins = box.Width * (box.Width < 20f ? 0.020f : 0.040f);
            RectangleF r = new RectangleF(box.X + ins, box.Y + ins, box.Width - ins * 2, box.Height - ins * 2);
            float rad = box.Width * 0.262f;

            using (GraphicsPath p = Theme.Round(r, rad))
            using (LinearGradientBrush br = new LinearGradientBrush(
                new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), a, b, 44f))
                g.FillPath(br, p);

            using (GraphicsPath p = Theme.Round(r, rad))
            using (LinearGradientBrush br = new LinearGradientBrush(
                new RectangleF(r.X, r.Y, r.Width, r.Height * 0.55f),
                Color.FromArgb(40, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillPath(br, p);
        }

        /// <summary>
        /// 品牌图形：一块屏幕的边框，里面一弯月。框表示"这是个显示屏"，
        /// 月表示"屏里的东西已经熄了"，两个意思叠在一个形状里。
        /// 24 网格，界面品牌方块和 exe 图标都调这里，保证长得一模一样。
        /// </summary>
        public static void DrawGlyph(Graphics g, RectangleF box, Color ink, Color ink2)
        {
            float u = box.Width / 24f;     // 24 网格
            float cx = box.X + box.Width / 2f, cy = box.Y + box.Height / 2f;

            // 20px 以下只留月亮：框线在这么小的格子里会吃掉一半像素，
            // 框和月挤在一起就成了一团，商业图标在这档一律简化。
            if (box.Width < 22f)
            {
                // 小格子里把咬口开得更大更深，否则像素不够，月牙会读成一个 L 形块
                Moon(g, cx + u * 0.55f, cy - u * 0.25f, u * 6.4f, ink, ink2, 1.18f, 0.72f);
                return;
            }

            float w = u * 17.0f, h = u * 15.6f;
            RectangleF r = new RectangleF(cx - w / 2f, cy - h / 2f, w, h);

            using (GraphicsPath p = Theme.Round(r, u * 4.0f))
            using (Pen pen = new Pen(ink, u * 2.25f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, p);
            }

            Moon(g, cx + u * 1.1f, cy - u * 0.6f, u * 3.8f, ink, ink2, 1.02f, 0.45f);
        }

        /// <summary>一弯月：整圆减去一个偏心的圆。必须用 Region 相减，XOR 画法出来是圆环。</summary>
        static void Moon(Graphics g, float mcx, float mcy, float R, Color ink, Color ink2, float crR, float dR)
        {
            using (GraphicsPath body = new GraphicsPath())
            using (GraphicsPath cut = new GraphicsPath())
            {
                body.AddEllipse(mcx - R, mcy - R, R * 2, R * 2);
                float cr = R * crR, d = R * dR;
                float a = -34f * (float)(Math.PI / 180.0);
                cut.AddEllipse(mcx + (float)Math.Cos(a) * d - cr,
                               mcy + (float)Math.Sin(a) * d - cr, cr * 2, cr * 2);
                using (Region rg = new Region(body))
                {
                    rg.Exclude(cut);
                    RectangleF b = rg.GetBounds(g);
                    using (LinearGradientBrush br = new LinearGradientBrush(
                        new RectangleF(b.X, b.Y - 1, Math.Max(b.Width, 1f), b.Height + 2), ink, ink2, 62f))
                        g.FillRegion(br, rg);
                }
            }
        }

        public static void WriteIco(string path)
        {
            int[] sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            MemoryStream[] imgs = new MemoryStream[sizes.Length];
            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap b = Render(sizes[i]))
                {
                    MemoryStream ms = new MemoryStream();
                    b.Save(ms, ImageFormat.Png);
                    imgs[i] = ms;
                }
            }

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                w.Write((ushort)0);
                w.Write((ushort)1);
                w.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((ushort)1);
                    w.Write((ushort)32);
                    w.Write((int)imgs[i].Length);
                    w.Write(offset);
                    offset += (int)imgs[i].Length;
                }
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write(imgs[i].ToArray());
                    imgs[i].Dispose();
                }
            }
        }
    }
}
