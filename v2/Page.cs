using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>页面基类：统一绘制与命中测试入口，坐标一律为窗口客户区绝对坐标。</summary>
    abstract class Page
    {
        public ShellForm Host;
        public float Scroll;
        public float ScrollMax;

        public abstract string Title { get; }
        public virtual bool Scrollable { get { return false; } }
        /// <summary>这一页当前是否露着性能卡片（决定后台要不要跑磁盘/网卡性能采集）。</summary>
        public virtual bool WantsPerf { get { return false; } }
        public abstract void Draw(Graphics g, RectangleF view);

        public virtual void OnTick() { }
        public virtual void OnDown(PointF p) { }
        /// <summary>右键。返回 true 表示这一页自己处理了（比如弹进程菜单），窗口就不再弹默认的复制菜单。</summary>
        public virtual bool OnRight(PointF p) { return false; }
        public virtual void OnMove(PointF p) { }
        public virtual void OnUp(PointF p) { }
        public virtual void OnWheel(int delta, PointF p) { }
        public virtual void OnKeyDown(KeyEventArgs e) { }
        public virtual void OnChar(char c) { }
        public virtual bool WantsKeys { get { return false; } }
        public virtual void OnShow() { }
        public virtual void Layout() { }

        /// <summary>
        /// 这一帧是否真的需要重画。返回 false 时主循环会跳过 Invalidate，
        /// 静止界面就从 60fps 空转掉到几乎零开销。默认 true（宁可多画，不可卡住）。
        /// </summary>
        public virtual bool Busy { get { return true; } }

        /// <summary>该点是否是可点击区域（用来把光标变成手型）。</summary>
        public virtual bool HandAt(PointF p) { return false; }

        protected void ClampScroll()
        {
            if (Scroll < 0) Scroll = 0;
            if (Scroll > ScrollMax) Scroll = ScrollMax;
        }
    }

    /// <summary>线性图标（1.6px 描边，24 网格）。</summary>
    static class Ico
    {
        public static void Draw(Graphics g, string name, RectangleF r, Color c, float w)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(r.X, r.Y);
            float s = r.Width / 24f;
            g.ScaleTransform(s, s);
            using (Pen p = new Pen(c, w / s))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                Path(g, p, name);
            }
            g.Restore(st);
        }

        static void Path(Graphics g, Pen p, string n)
        {
            switch (n)
            {
                case "timer":
                    g.DrawEllipse(p, 3.2f, 3.2f, 17.6f, 17.6f);
                    g.DrawLine(p, 12f, 7.4f, 12f, 12.2f);
                    g.DrawLine(p, 12f, 12.2f, 15.6f, 14f);
                    break;
                case "monitor":
                    g.DrawLine(p, 2.5f, 14.5f, 6.5f, 14.5f);
                    g.DrawLine(p, 6.5f, 14.5f, 8.5f, 8.5f);
                    g.DrawLine(p, 8.5f, 8.5f, 11f, 17f);
                    g.DrawLine(p, 11f, 17f, 13.5f, 5f);
                    g.DrawLine(p, 13.5f, 5f, 16f, 14.5f);
                    g.DrawLine(p, 16f, 14.5f, 21.5f, 14.5f);
                    break;
                case "process":
                    g.DrawLine(p, 9.5f, 6.5f, 20.5f, 6.5f);
                    g.DrawLine(p, 9.5f, 12f, 20.5f, 12f);
                    g.DrawLine(p, 9.5f, 17.5f, 20.5f, 17.5f);
                    g.DrawEllipse(p, 3.6f, 5.4f, 2.4f, 2.4f);
                    g.DrawEllipse(p, 3.6f, 10.9f, 2.4f, 2.4f);
                    g.DrawEllipse(p, 3.6f, 16.4f, 2.4f, 2.4f);
                    break;
                case "device":
                    {
                        GraphicsPath box = new GraphicsPath();
                        box.AddArc(2.6f, 4f, 5f, 5f, 180, 90);
                        box.AddArc(16.4f, 4f, 5f, 5f, 270, 90);
                        box.AddArc(16.4f, 13f, 5f, 5f, 0, 90);
                        box.AddArc(2.6f, 13f, 5f, 5f, 90, 90);
                        box.CloseFigure();
                        g.DrawPath(p, box);
                        box.Dispose();
                        g.DrawLine(p, 9f, 20.6f, 15f, 20.6f);
                        g.DrawLine(p, 12f, 18f, 12f, 20.6f);
                    }
                    break;
                case "settings":
                    {
                        g.DrawEllipse(p, 9f, 9f, 6f, 6f);
                        GraphicsPath ring = new GraphicsPath();
                        const float cx = 12f, cy = 12f;
                        for (int i = 0; i < 8; i++)
                        {
                            float ang = (float)(i * Math.PI / 4.0);
                            float x1 = cx + (float)Math.Cos(ang) * 7.2f;
                            float y1 = cy + (float)Math.Sin(ang) * 7.2f;
                            float x2 = cx + (float)Math.Cos(ang) * 9.6f;
                            float y2 = cy + (float)Math.Sin(ang) * 9.6f;
                            g.DrawLine(p, x1, y1, x2, y2);
                        }
                        ring.Dispose();
                        g.DrawEllipse(p, 4.8f, 4.8f, 14.4f, 14.4f);
                    }
                    break;
                case "moon":
                    {
                        // 实心月牙：两段同半径圆弧拼出来的月牙缩到 16px 会散成一条缝，
                        // 改成和品牌图标同一套「外圆减偏心圆」的画法
                        using (GraphicsPath m = Theme.MoonPath(new RectangleF(3.2f, 2.6f, 17.6f, 17.6f), 0.58f, -0.34f, 0.90f))
                        using (SolidBrush b = new SolidBrush(p.Color))
                            g.FillPath(b, m);
                    }
                    break;
                case "sun":
                    // 实心圆 + 8 条粗光芒：原来是空心细圆加短光芒，16px 下糊成一圈锯齿
                    using (SolidBrush sb = new SolidBrush(p.Color))
                        g.FillEllipse(sb, 8.4f, 8.4f, 7.2f, 7.2f);
                    using (Pen sp = new Pen(p.Color, p.Width * 1.3f))
                    {
                        sp.StartCap = LineCap.Round;
                        sp.EndCap = LineCap.Round;
                        for (int i = 0; i < 8; i++)
                        {
                            float ang = (float)(i * Math.PI / 4.0);
                            float x1 = 12f + (float)Math.Cos(ang) * 6.6f;
                            float y1 = 12f + (float)Math.Sin(ang) * 6.6f;
                            float x2 = 12f + (float)Math.Cos(ang) * 9.2f;
                            float y2 = 12f + (float)Math.Sin(ang) * 9.2f;
                            g.DrawLine(sp, x1, y1, x2, y2);
                        }
                    }
                    break;
                case "collapse":
                    {
                        GraphicsPath box = new GraphicsPath();
                        box.AddArc(2.6f, 4.6f, 4.4f, 4.4f, 180, 90);
                        box.AddArc(17f, 4.6f, 4.4f, 4.4f, 270, 90);
                        box.AddArc(17f, 15f, 4.4f, 4.4f, 0, 90);
                        box.AddArc(2.6f, 15f, 4.4f, 4.4f, 90, 90);
                        box.CloseFigure();
                        g.DrawPath(p, box);
                        box.Dispose();
                        g.DrawLine(p, 9f, 4.6f, 9f, 19.4f);
                    }
                    break;
                case "min":
                    g.DrawLine(p, 6f, 12f, 18f, 12f);
                    break;
                case "close":
                    g.DrawLine(p, 7f, 7f, 17f, 17f);
                    g.DrawLine(p, 17f, 7f, 7f, 17f);
                    break;
                case "lock":
                    {
                        GraphicsPath b = new GraphicsPath();
                        b.AddArc(5.4f, 10.4f, 13.2f, 11f, 180, 90);
                        b.AddArc(5.4f, 10.4f, 13.2f, 11f, 270, 180);
                        b.CloseFigure();
                        g.FillPath(new SolidBrush(Color.FromArgb(60, p.Color)), b);
                        g.DrawPath(p, b);
                        b.Dispose();
                        g.DrawArc(p, 8.2f, 4.2f, 7.6f, 9.6f, 180, 180);
                        g.DrawLine(p, 15.8f, 9f, 15.8f, 10.6f);
                        g.DrawLine(p, 8.2f, 9f, 8.2f, 10.6f);
                    }
                    break;
                case "eye":
                    {
                        GraphicsPath e = new GraphicsPath();
                        e.AddBezier(2.6f, 12f, 6f, 6.6f, 18f, 6.6f, 21.4f, 12f);
                        e.AddBezier(18f, 17.4f, 6f, 17.4f, 2.6f, 12f, 2.6f, 12f);
                        e.CloseFigure();
                        g.DrawPath(p, e);
                        e.Dispose();
                        g.DrawEllipse(p, 9.4f, 9.4f, 5.2f, 5.2f);
                    }
                    break;
                case "power":
                    g.DrawArc(p, 4.4f, 5.6f, 15.2f, 15.2f, -52, 284);
                    g.DrawLine(p, 12f, 3.4f, 12f, 11.4f);
                    break;
                case "mic":
                    {
                        GraphicsPath b = new GraphicsPath();
                        b.AddArc(9f, 3f, 6f, 6f, 180, 180);
                        b.AddLine(15f, 11.4f, 9f, 11.4f);
                        b.CloseFigure();
                        g.DrawPath(p, b);
                        b.Dispose();
                        g.DrawArc(p, 5.4f, 7f, 13.2f, 9f, 0, 180);
                        g.DrawLine(p, 12f, 17.4f, 12f, 20.4f);
                        g.DrawLine(p, 8.6f, 20.4f, 15.4f, 20.4f);
                    }
                    break;
                case "spk":
                    {
                        GraphicsPath b = new GraphicsPath();
                        b.AddPolygon(new PointF[] { new PointF(4f, 9.4f), new PointF(7.6f, 9.4f),
                            new PointF(12f, 5.4f), new PointF(12f, 18.6f), new PointF(7.6f, 14.6f), new PointF(4f, 14.6f) });
                        b.CloseFigure();
                        g.DrawPath(p, b);
                        b.Dispose();
                        g.DrawArc(p, 12.4f, 8.4f, 5f, 7.2f, -70, 140);
                        g.DrawArc(p, 14.4f, 5.6f, 6.6f, 12.8f, -70, 140);
                    }
                    break;
                case "bt":
                    g.DrawLine(p, 8f, 8.4f, 16f, 15.6f);
                    g.DrawLine(p, 16f, 15.6f, 12f, 19.6f);
                    g.DrawLine(p, 12f, 19.6f, 12f, 4.4f);
                    g.DrawLine(p, 12f, 4.4f, 16f, 8.4f);
                    g.DrawLine(p, 16f, 8.4f, 8f, 15.6f);
                    break;
                case "screen":
                    {
                        GraphicsPath box = new GraphicsPath();
                        box.AddArc(2.8f, 4.4f, 4.4f, 4.4f, 180, 90);
                        box.AddArc(16.8f, 4.4f, 4.4f, 4.4f, 270, 90);
                        box.AddArc(16.8f, 13.4f, 4.4f, 4.4f, 0, 90);
                        box.AddArc(2.8f, 13.4f, 4.4f, 4.4f, 90, 90);
                        box.CloseFigure();
                        g.DrawPath(p, box);
                        box.Dispose();
                        g.DrawLine(p, 12f, 17.8f, 12f, 20.2f);
                        g.DrawLine(p, 8.6f, 20.2f, 15.4f, 20.2f);
                    }
                    break;
                case "disk":
                    g.DrawEllipse(p, 4f, 4.6f, 16f, 6f);
                    g.DrawArc(p, 4f, 11f, 16f, 6f, 0, 180);
                    g.DrawLine(p, 4f, 7.6f, 4f, 16.6f);
                    g.DrawLine(p, 20f, 7.6f, 20f, 16.6f);
                    g.DrawArc(p, 4f, 13.6f, 16f, 6f, 0, 180);
                    break;
                case "cpu":
                    {
                        GraphicsPath box = new GraphicsPath();
                        box.AddArc(6f, 6f, 4f, 4f, 180, 90);
                        box.AddArc(14f, 6f, 4f, 4f, 270, 90);
                        box.AddArc(14f, 14f, 4f, 4f, 0, 90);
                        box.AddArc(6f, 14f, 4f, 4f, 90, 90);
                        box.CloseFigure();
                        g.DrawPath(p, box);
                        box.Dispose();
                        g.DrawRectangle(p, 10.4f, 10.4f, 3.2f, 3.2f);
                        for (int i = 0; i < 3; i++)
                        {
                            float o = 8f + i * 4f;
                            g.DrawLine(p, o, 6f, o, 3.4f);
                            g.DrawLine(p, o, 18f, o, 20.6f);
                            g.DrawLine(p, 6f, o, 3.4f, o);
                            g.DrawLine(p, 18f, o, 20.6f, o);
                        }
                    }
                    break;
                case "down":
                    g.DrawLine(p, 12f, 4.4f, 12f, 15.4f);
                    g.DrawLine(p, 12f, 15.4f, 7.4f, 10.8f);
                    g.DrawLine(p, 12f, 15.4f, 16.6f, 10.8f);
                    g.DrawLine(p, 4.6f, 19.4f, 19.4f, 19.4f);
                    break;
                case "up":
                    g.DrawLine(p, 12f, 19.4f, 12f, 8.4f);
                    g.DrawLine(p, 12f, 8.4f, 7.4f, 13f);
                    g.DrawLine(p, 12f, 8.4f, 16.6f, 13f);
                    g.DrawLine(p, 4.6f, 4.4f, 19.4f, 4.4f);
                    break;
                case "gauge":
                    // 仪表盘：开口朝下的表盘弧 + 指向右上的指针
                    g.DrawArc(p, 3.4f, 3.4f, 17.2f, 17.2f, 135f, 270f);
                    g.DrawLine(p, 12f, 12f, 18.2f, 6.0f);
                    break;
                default:
                    g.DrawEllipse(p, 4f, 4f, 16f, 16f);
                    break;
            }
        }
    }
}
