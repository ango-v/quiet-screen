using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace QuietScreen
{
    /// <summary>
    /// 界面文本的命中表 + 整条复制。
    ///
    /// 全窗口的文字只有一个出口（Skin.Text / TextL / TextR / TextC），
    /// 在那里登记「字符串 + 矩形 + 字体」，就自动覆盖五个页面，几十处绘制一行都不用改。
    ///
    /// 交互只保留**双击复制整条**：之前做过字符级拖选，但逐字符宽度靠 MeasureString
    /// 前缀测量，和 GDI+ 实际排版有零点几像素的偏差，拖到后面几位就开始错位，
    /// 反而比"整条复制"难用。双击是离散的，不依赖字符级精度。
    ///
    /// 性能：只登记不测量，宽度要到双击命中时才按需算一次，算完缓存在 span 上
    /// （文本或字体变了才失效），静止时开销就是几次赋值。
    /// </summary>
    static class TextSelect
    {
        public sealed class Span
        {
            public string Text;
            public RectangleF Rect;
            public Font Font;
            public StringAlignment Align;
            public float[] W;        // 前缀宽度：W[i] = 前 i 个字符的宽度
            public string WText;
            public Font WFont;
        }

        const float Pad = 3f;        // 命中判定放宽，贴着字边缘也能点中

        static readonly List<Span> All = new List<Span>();
        static int used;
        static Bitmap mbmp;
        static Graphics mg;

        public static int Count
        {
            get { return used; }
        }

        // ---------- 登记 ----------

        /// <summary>每帧绘制开始时调用一次，之后 Add 的就是本帧的文本。</summary>
        public static void FrameBegin() { used = 0; }

        public static void Add(string s, Font f, RectangleF r, StringAlignment ha)
        {
            if (s == null || s.Length == 0) return;
            if (r.Width <= 1f || r.Height <= 1f) return;
            Span sp;
            if (used < All.Count) sp = All[used];
            else { sp = new Span(); All.Add(sp); }
            sp.Text = s;
            sp.Rect = r;
            sp.Font = f;
            sp.Align = ha;
            used++;
        }

        // ---------- 测量 ----------

        static Graphics M()
        {
            if (mg == null)
            {
                mbmp = new Bitmap(1, 1);
                mg = Graphics.FromImage(mbmp);
            }
            return mg;
        }

        static float[] Prefix(Span sp)
        {
            if (sp.W != null && sp.WText == sp.Text && sp.WFont == sp.Font) return sp.W;
            Graphics g = M();
            StringFormat sf = StringFormat.GenericTypographic;
            int n = sp.Text.Length;
            float[] w = new float[n + 1];
            string s = sp.Text;
            for (int i = 1; i <= n; i++)
                w[i] = g.MeasureString(s.Substring(0, i), sp.Font, PointF.Empty, sf).Width;
            sp.W = w;
            sp.WText = s;
            sp.WFont = sp.Font;
            return w;
        }

        static float TextW(Span sp)
        {
            float[] w = Prefix(sp);
            return w[w.Length - 1];
        }

        static float X0(Span sp)
        {
            float tw = TextW(sp);
            if (sp.Align == StringAlignment.Center) return sp.Rect.X + (sp.Rect.Width - tw) / 2f;
            if (sp.Align == StringAlignment.Far) return sp.Rect.Right - tw;
            return sp.Rect.X;
        }

        // ---------- 命中 ----------

        /// <summary>点在哪一条文字上；没有就返回 false。后画的在上面，所以从后往前找。</summary>
        public static bool Hit(PointF p, out int si)
        {
            si = -1;
            for (int i = used - 1; i >= 0; i--)
            {
                Span sp = All[i];
                if (p.Y < sp.Rect.Y - Pad || p.Y > sp.Rect.Bottom + Pad) continue;
                float x0 = X0(sp);
                float x1 = x0 + TextW(sp);
                if (p.X < x0 - Pad || p.X > x1 + Pad) continue;
                si = i;
                return true;
            }
            return false;
        }

        public static string GetSpan(int i)
        {
            if (i < 0 || i >= used) return "";
            return All[i].Text;
        }

        /// <summary>某条文字真正占据的矩形中心（自检用来模拟"点在字上"）。</summary>
        public static PointF Center(int i)
        {
            if (i < 0 || i >= used) return PointF.Empty;
            Span sp = All[i];
            float x0 = X0(sp);
            return new PointF(x0 + TextW(sp) / 2f, sp.Rect.Y + sp.Rect.Height / 2f);
        }

        /// <summary>按内容查一条文本的下标（自检用）。</summary>
        public static int Find(string sub)
        {
            if (sub == null) return -1;
            for (int i = 0; i < used; i++)
                if (All[i].Text != null && All[i].Text.IndexOf(sub) >= 0) return i;
            return -1;
        }

        // ---------- 取文本 ----------

        /// <summary>
        /// 按视觉行聚簇后拼接：行间换行，行内按 x 从左到右、用空格连接。
        /// 直接按 Rect.Y 精确排序会把「差 1~2px 的同一行」拆成两行，复制出来顺序就乱了。
        /// </summary>
        public static string GetPageText()
        {
            if (used <= 0) return "";

            List<int> idx = new List<int>();
            for (int i = 0; i < used; i++) idx.Add(i);

            idx.Sort(delegate (int x, int y)
            {
                return (All[x].Rect.Y + All[x].Rect.Height * 0.5f)
                    .CompareTo(All[y].Rect.Y + All[y].Rect.Height * 0.5f);
            });

            List<List<int>> lines = new List<List<int>>();
            List<float> cy = new List<float>();
            List<float> hh = new List<float>();

            for (int k = 0; k < idx.Count; k++)
            {
                int i = idx[k];
                float y = All[i].Rect.Y + All[i].Rect.Height * 0.5f;
                float h = Math.Max(6f, All[i].Rect.Height);
                int at = -1;
                if (lines.Count > 0)
                {
                    int last = lines.Count - 1;
                    float tol = Math.Min(hh[last], h) * 0.6f;
                    if (tol < 3f) tol = 3f;
                    if (Math.Abs(y - cy[last]) <= tol) at = last;
                }
                if (at < 0)
                {
                    lines.Add(new List<int>());
                    cy.Add(y);
                    hh.Add(h);
                    at = lines.Count - 1;
                }
                lines[at].Add(i);
            }

            StringBuilder sb = new StringBuilder();
            for (int L = 0; L < lines.Count; L++)
            {
                List<int> one = lines[L];
                one.Sort(delegate (int x, int y) { return All[x].Rect.X.CompareTo(All[y].Rect.X); });
                bool wrote = false;
                for (int k = 0; k < one.Count; k++)
                {
                    string piece = (All[one[k]].Text ?? "").Trim();
                    if (piece.Length == 0) continue;
                    if (wrote) sb.Append(' ');
                    sb.Append(piece);
                    wrote = true;
                }
                if (wrote && L < lines.Count - 1) sb.Append("\r\n");
            }
            return sb.ToString();
        }
    }
}
