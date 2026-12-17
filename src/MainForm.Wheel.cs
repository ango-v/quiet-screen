using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuietScreen
{
    public sealed partial class MainForm
    {
        // ---------------- 滚轮状态 ----------------
        internal double[] wpos = new double[3];
        double[] wvel = new double[3];
        double[] wtarget = new double[3];
        bool[] wtargetActive = new bool[3];

        int dragCol = -1;
        Point dragOrigin;
        double dragPos0;

        int lastClickCol = -1;
        DateTime lastClickTime = DateTime.MinValue;
        Point lastClickPt;

        internal int editCol = -1;
        internal string editBuf = "";
        bool caretOn;
        Timer caretTimer;

        internal static readonly string[] Units = new string[] { "时", "分", "秒" };

        internal int WheelMax(int c) { return c == 0 ? 23 : 59; }
        internal float RowH() { return Dpi.F(46f); }

        static int Mod(int a, int n) { int r = a % n; return r < 0 ? r + n : r; }

        internal void InitWheels()
        {
            wpos[0] = 0; wpos[1] = 0; wpos[2] = 0;
        }

        internal void SetWheel(int c, int v)
        {
            if (c < 0 || c > 2) return;
            if (v < 0) v = 0;
            if (v > WheelMax(c)) v = WheelMax(c);
            wpos[c] = v;
            wvel[c] = 0;
            wtargetActive[c] = false;
        }

        internal int WheelColumnAt(Point p)
        {
            if (!rCard.Contains(p)) return -1;
            if (p.Y < rPicker.Y - Dpi.F(6) || p.Y > rPicker.Bottom + Dpi.F(6)) return -1;
            float colW = rPicker.Width / 3f;
            int c = (int)((p.X - rPicker.X) / colW);
            if (c < 0) c = 0;
            if (c > 2) c = 2;
            return c;
        }

        // ---------------- 动画步进 ----------------
        internal bool StepWheels()
        {
            bool changed = false;
            for (int c = 0; c < 3; c++)
            {
                if (dragCol == c) continue;

                if (wtargetActive[c])
                {
                    double d = wtarget[c] - wpos[c];
                    if (Math.Abs(d) < 0.004) { wpos[c] = wtarget[c]; wtargetActive[c] = false; }
                    else wpos[c] += d * 0.26;
                    changed = true;
                    continue;
                }

                if (Math.Abs(wvel[c]) > 0.012)
                {
                    wpos[c] += wvel[c];
                    wvel[c] *= 0.88;
                    changed = true;
                    continue;
                }
                wvel[c] = 0;

                double r = Math.Round(wpos[c]);
                double diff = r - wpos[c];
                if (Math.Abs(diff) > 0.0015) { wpos[c] += diff * 0.32; changed = true; }
                else if (wpos[c] != r) { wpos[c] = r; changed = true; }
            }
            return changed;
        }

        // ---------------- 绘制 ----------------
        internal void DrawWheels(Graphics g, Color ac1, Color ac2)
        {
            RectangleF card = new RectangleF(rCard.X + shakeOff, rCard.Y, rCard.Width, rCard.Height);
            float rowH = RowH();
            float cy = card.Y + card.Height / 2f;
            float colW = rPicker.Width / 3f;

            GraphicsState st = g.Save();
            using (GraphicsPath clip = Theme.Round(card, Dpi.F(26)))
                g.SetClip(clip);

            // 中央高亮胶囊
            RectangleF pill = new RectangleF(card.X + Dpi.F(11), cy - rowH / 2f + Dpi.F(1),
                                             card.Width - Dpi.F(22), rowH - Dpi.F(2));
            using (GraphicsPath p = Theme.Round(pill, Dpi.F(17)))
            using (SolidBrush b = new SolidBrush(Theme.Pill))
                g.FillPath(b, p);

            for (int c = 0; c < 3; c++)
            {
                double pos = wpos[c];
                int center = (int)Math.Floor(pos + 0.5);
                double frac = pos - center;
                float cx = rPicker.X + colW * (c + 0.5f) + shakeOff;

                for (int k = -3; k <= 3; k++)
                {
                    double t = k - frac;
                    double ad = Math.Abs(t);
                    if (ad > 2.85) continue;

                    int val = Mod(center + k, WheelMax(c) + 1);
                    float y = cy + (float)t * rowH;

                    int alpha = (int)(255.0 * Math.Max(0.0, 1.0 - ad / 2.35));
                    if (alpha < 4) continue;
                    float scale = (float)(1.0 - 0.27 * Math.Min(ad, 1.0)
                                        - 0.16 * Math.Max(0.0, Math.Min(ad - 1.0, 1.0)));

                    GraphicsState gs = g.Save();
                    g.TranslateTransform(cx, y);
                    g.ScaleTransform(scale, scale);

                    bool editing = (editCol == c) && ad < 0.5;
                    if (editing)
                    {
                        string shown = editBuf.Length > 0 ? editBuf : val.ToString("00");
                        SizeF sz = g.MeasureString(shown, Theme.wEdit, 400, StringFormat.GenericTypographic);
                        RectangleF hl = new RectangleF(-sz.Width / 2f - Dpi.F(5), -rowH * 0.42f,
                                                       sz.Width + Dpi.F(10), rowH * 0.84f);
                        using (GraphicsPath hp = Theme.Round(hl, Dpi.F(9)))
                        using (SolidBrush hb = new SolidBrush(Theme.Alpha(ac1, 30)))
                            g.FillPath(hb, hp);

                        Theme.TextC(g, shown, Theme.wEdit, Theme.Ink,
                            new RectangleF(-Dpi.F(90), -rowH / 2f, Dpi.F(180), rowH));

                        if (caretOn)
                        {
                            using (SolidBrush b = new SolidBrush(ac1))
                                g.FillRectangle(b, sz.Width / 2f + Dpi.F(2), -Dpi.F(13), Dpi.F(1.8f), Dpi.F(26));
                        }
                    }
                    else
                    {
                        string s = val.ToString("00");
                        Theme.TextC(g, s, Theme.w0, Theme.Alpha(Theme.Ink, alpha),
                            new RectangleF(-Dpi.F(90), -rowH / 2f - Dpi.F(1.5f), Dpi.F(180), rowH));

                        if (ad < 0.55)
                        {
                            float hw = g.MeasureString(s, Theme.w0, 400, StringFormat.GenericTypographic).Width / 2f;
                            int ua = (int)(255 * (1 - ad / 0.55));
                            Theme.Text(g, Units[c], Theme.fUnit, Theme.Alpha(Theme.Ink3, ua),
                                new RectangleF(hw + Dpi.F(5), -rowH / 2f - Dpi.F(1.5f), Dpi.F(40), rowH),
                                StringAlignment.Near, StringAlignment.Center);
                        }
                    }
                    g.Restore(gs);
                }
            }

            // 上下渐隐（跟随卡片底色，深夜模式下才不会有白色残留）
            float fadeH = Dpi.F(40);
            Color cardC = Theme.Card;
            Color card0 = Color.FromArgb(0, cardC.R, cardC.G, cardC.B);
            RectangleF ftop = new RectangleF(card.X, card.Y, card.Width, fadeH);
            using (LinearGradientBrush b = new LinearGradientBrush(ftop, cardC, card0, 90f))
                g.FillRectangle(b, ftop);
            RectangleF fbot = new RectangleF(card.X, card.Bottom - fadeH, card.Width, fadeH);
            using (LinearGradientBrush b = new LinearGradientBrush(fbot, card0, cardC, 90f))
                g.FillRectangle(b, fbot);

            g.Restore(st);
        }

        // ---------------- 交互 ----------------
        internal void BeginDrag(MouseEventArgs e)
        {
            int c = WheelColumnAt(e.Location);
            if (c < 0) return;
            if (editCol >= 0 && editCol != c) CommitEdit();
            dragCol = c;
            dragOrigin = e.Location;
            dragPos0 = wpos[c];
            wvel[c] = 0;
            wtargetActive[c] = false;
            Capture = true;
        }

        internal void DragWheel(MouseEventArgs e)
        {
            if (dragCol < 0) return;
            float rowH = RowH();
            double np = dragPos0 - (e.Y - dragOrigin.Y) / rowH;
            double d = np - wpos[dragCol];
            wvel[dragCol] = d * 0.5;
            wpos[dragCol] = np;
            if (hintError != null) { hintError = null; }
            Invalidate();
        }

        internal void EndDrag()
        {
            if (dragCol < 0) return;
            if (Math.Abs(wvel[dragCol]) < 0.02) wvel[dragCol] = 0;
            dragCol = -1;
            Capture = false;
            Invalidate();
        }

        internal void BeginEdit(int c)
        {
            if (c < 0) return;
            editCol = c;
            editBuf = "";
            caretOn = true;
            wvel[c] = 0;
            wtargetActive[c] = false;
            if (caretTimer == null)
            {
                caretTimer = new Timer();
                caretTimer.Interval = 520;
                caretTimer.Tick += delegate { caretOn = !caretOn; Invalidate(); };
            }
            caretTimer.Start();
            Invalidate();
        }

        internal void CommitEdit()
        {
            if (editCol < 0) return;
            int c = editCol;
            if (editBuf.Length > 0)
            {
                int v;
                if (!int.TryParse(editBuf, out v)) v = 0;
                if (v > WheelMax(c)) v = WheelMax(c);
                SetValueAnimated(c, v);
            }
            editCol = -1;
            editBuf = "";
            if (caretTimer != null) caretTimer.Stop();
            Invalidate();
        }

        internal void TypeDigit(char d)
        {
            if (editCol < 0) return;
            if (editBuf.Length >= 2) editBuf = "";
            editBuf += d;
            int v;
            if (int.TryParse(editBuf, out v) && v > WheelMax(editCol))
            {
                // 超过上限时保留但提交时会夹取，这里给个视觉上限处理
            }
            caretOn = true;
            Invalidate();
        }

        internal void StepEdit(int dir)
        {
            if (editCol < 0) return;
            int v = editBuf.Length > 0 ? int.Parse(editBuf) : WheelValue(editCol);
            v += dir;
            if (v < 0) v = WheelMax(editCol);
            if (v > WheelMax(editCol)) v = 0;
            editBuf = v.ToString("00");
            Invalidate();
        }

        internal void SetValueAnimated(int c, int v)
        {
            int n = WheelMax(c) + 1;
            double cur = wpos[c];
            double target = v + Math.Round((cur - v) / (double)n) * n;
            wtarget[c] = target;
            wtargetActive[c] = true;
            wvel[c] = 0;
        }

        /// <summary>相对步进（滚轮 / 方向键），只动一两格也保持顺滑。</summary>
        internal void NudgeWheel(int c, int steps)
        {
            if (c < 0 || c > 2) return;
            wtarget[c] = Math.Round(wpos[c]) + steps;
            wtargetActive[c] = true;
            wvel[c] = 0;
        }
    }
}



