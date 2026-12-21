using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuietScreen
{
    /// <summary>设置页：外观主题 / 深夜 / 行为 / 热键 / 数据 / 版本。</summary>
    sealed class SettingsPage : Page
    {
        public override string Title { get { return "设置"; } }
        public override bool Scrollable { get { return true; } }

        static readonly string[] SkinKeys = new string[] { "purple", "orange", "green", "blue", "pink" };
        static readonly string[] SkinNames = new string[] { "雾紫", "暮橙", "松绿", "海蓝", "樱粉" };

        RectangleF rSkinCard, rSw1, rSw2, rSw3, rSw4, rSw5, rVer, rRowCustom, rRowBg;

        public override void Layout() { }

        public override void Draw(Graphics g, RectangleF v)
        {
            float pad = Dpi.F(16);
            float y = v.Y - Scroll;
            float w = v.Width;

            // ---------- 外观 ----------
            Skin.TextL(g, "外观", Skin.FB(11f), Skin.Ink3, new RectangleF(v.X + Dpi.F(4), y, Dpi.F(200), Dpi.F(16)));
            y += Dpi.F(20);

            RectangleF card = new RectangleF(v.X, y, w, Dpi.F(264));
            rSkinCard = card;
            Skin.CardBox(g, card, Dpi.F(16));

            Skin.TextL(g, "主题", Skin.F(14f), Skin.Ink,
                new RectangleF(card.X + pad, card.Y + Dpi.F(14), Dpi.F(120), Dpi.F(18)));

            // 主题不再是「一块纯色」：每个选项画一张小窗口缩略图，
            // 底色、卡片、强调色一起给出来，选之前就能看出整套长什么样。
            float sh = Dpi.F(56);
            float sy = card.Y + Dpi.F(46);
            for (int i = 0; i < 5; i++)
            {
                RectangleF sq = TileRect(card, i);
                bool on = AppState.Skin == SkinKeys[i];
                Color p1, bgc, cdc;
                Skin.Preview(SkinKeys[i], out p1, out bgc, out cdc);

                Theme.Fill(g, sq, Dpi.F(11), bgc);
                Theme.Stroke(g, sq, Dpi.F(11), Color.FromArgb(Skin.Night > .5f ? 30 : 20, Skin.Ink), 1f);
                // 品牌小方块
                Theme.Fill(g, new RectangleF(sq.X + Dpi.F(8), sq.Y + Dpi.F(8), Dpi.F(12), Dpi.F(12)),
                    Dpi.F(4), p1);
                // 模拟内容卡片
                RectangleF mini = new RectangleF(sq.X + Dpi.F(8), sq.Y + Dpi.F(26),
                                                 sq.Width - Dpi.F(16), Dpi.F(22));
                Theme.Fill(g, mini, Dpi.F(5), cdc);
                // 卡片里一条强调色
                Theme.Fill(g, new RectangleF(mini.X + Dpi.F(5), mini.Y + Dpi.F(7),
                    Dpi.F(22), Dpi.F(4)), Dpi.F(2), p1);

                if (on)
                {
                    using (Pen pen = new Pen(Skin.P1, Dpi.F(2f)))
                        g.DrawPath(pen, Theme.Round(new RectangleF(sq.X - Dpi.F(3.5f), sq.Y - Dpi.F(3.5f),
                            sq.Width + Dpi.F(7), sq.Height + Dpi.F(7)), Dpi.F(14.5f)));
                }
                Skin.TextC(g, SkinNames[i], Skin.F(12f), on ? Skin.Ink : Skin.Ink2,
                    new RectangleF(sq.X - Dpi.F(8), sq.Bottom + Dpi.F(8), sq.Width + Dpi.F(16), Dpi.F(17)));
            }

            float ry = sy + sh + Dpi.F(44);
            Row(g, card, ref ry, "自定义配色", "选一个主色，整套配色跟着变", "", false);
            Row(g, card, ref ry, "背景图片",
                string.IsNullOrEmpty(AppState.BgImage) ? "选一张图铺在窗口里（再点一次清除）"
                    : "已启用 · 再点一次清除", "", false);

            y = card.Bottom + Dpi.F(16);

            // ---------- 行为 ----------
            Skin.TextL(g, "行为", Skin.FB(11f), Skin.Ink3, new RectangleF(v.X + Dpi.F(4), y, Dpi.F(200), Dpi.F(16)));
            y += Dpi.F(20);

            RectangleF c2r = new RectangleF(v.X, y, w, Dpi.F(404));
            Skin.CardBox(g, c2r, Dpi.F(16));
            float ry2 = c2r.Y + Dpi.F(6);
            rSw1 = Row(g, c2r, ref ry2, "深夜模式", "整体转暖暗色，夜里看不刺眼", "", true);
            rSw2 = Row(g, c2r, ref ry2, "传完自动关机", "下载静默满 5 分钟 · 关机前 60 秒可取消", "", true);
            rSw3 = Row(g, c2r, ref ry2, "开机自动启动", "随系统登录启动", "", true);
            rSw5 = Row(g, c2r, ref ry2, "关掉后仍可呼出",
                "留在后台占着热键，程序退出后按一下也能拉起来 · 不需要管理员权限", "", true);
            Row(g, c2r, ref ry2, "呼出热键", "Esc 下面那个 ` 键", "Ctrl + Shift + ~", true);
            Row(g, c2r, ref ry2, "退出息屏热键", "同 UU 远程：Ctrl+Alt+P，撞车自动换下一个", "Ctrl + Alt + P", true);
            rSw4 = Row(g, c2r, ref ry2, "刷新间隔", "0.5 秒更灵敏，2 秒更省电",
                AppState.RefreshMs == 500 ? "0.5 秒" : (AppState.RefreshMs == 2000 ? "2.0 秒" : "1.0 秒"), true);

            y = c2r.Bottom + Dpi.F(16);

            // ---------- 数据 ----------
            RectangleF c3 = new RectangleF(v.X, y, w, Dpi.F(118));
            Skin.CardBox(g, c3, Dpi.F(16));
            float ry3 = c3.Y + Dpi.F(6);
            Row(g, c3, ref ry3, "数据与日志", Program.DataDir, "打开", false);
            Row(g, c3, ref ry3, "版本", AppState.Version + " · 本地构建", "", false);

            y = c3.Bottom + Dpi.F(20);
            // 同 MonitorPage：y 已含 -Scroll，算上限时要加回，避免形成滚动反馈振荡
            ScrollMax = Math.Max(0, (y + Scroll) - v.Bottom + Dpi.F(8));
            ClampScroll();
        }

        void PreviewColors(string key, out Color c1, out Color c2)
        {
            if (key == "orange") { c1 = Color.FromArgb(255, 154, 94); c2 = Color.FromArgb(255, 90, 60); }
            else if (key == "green") { c1 = Color.FromArgb(55, 201, 160); c2 = Color.FromArgb(42, 158, 134); }
            else if (key == "blue") { c1 = Color.FromArgb(75, 140, 255); c2 = Color.FromArgb(63, 198, 240); }
            else if (key == "pink") { c1 = Color.FromArgb(255, 126, 179); c2 = Color.FromArgb(255, 90, 138); }
            else { c1 = Color.FromArgb(96, 112, 255); c2 = Color.FromArgb(150, 96, 250); }
        }

        /// <summary>一行设置项；isToggle=true 时右侧画开关，返回开关矩形。</summary>
        RectangleF Row(Graphics g, RectangleF card, ref float y, string title, string sub, string right, bool isToggle)
        {
            float pad = Dpi.F(16);
            float h = Dpi.F(56);
            RectangleF row = new RectangleF(card.X + pad, y, card.Width - pad * 2, h);

            if (title == "自定义配色") rRowCustom = row;
            if (title == "背景图片") rRowBg = row;

            Skin.TextL(g, title, Skin.F(14f), Skin.Ink,
                new RectangleF(row.X, row.Y + Dpi.F(7), row.Width - Dpi.F(120), Dpi.F(19)));
            if (!string.IsNullOrEmpty(sub))
                Skin.TextL(g, sub, Skin.F(12f), Skin.Ink3,
                    new RectangleF(row.X, row.Y + Dpi.F(28), row.Width - Dpi.F(120), Dpi.F(17)));

            RectangleF swr = new RectangleF(row.Right - Dpi.F(38), row.Y + h / 2f - Dpi.F(11), Dpi.F(38), Dpi.F(22));
            bool isSwitch = isToggle && (title == "深夜模式" || title == "传完自动关机"
                                       || title == "开机自动启动" || title == "刷新间隔"
                                       || title == "关掉后仍可呼出");
            if (isSwitch)
            {
                if (title == "深夜模式") Skin.Toggle(g, swr, AppState.Night);
                else if (title == "传完自动关机") Skin.Toggle(g, swr, AppState.AutoOffOnTransfer);
                else if (title == "开机自动启动") Skin.Toggle(g, swr, AppState.AutoStart);
                else if (title == "关掉后仍可呼出") Skin.Toggle(g, swr, AppState.Guard);
                else
                {
                    // 刷新间隔：三挡，用胶囊显示当前值
                    RectangleF pill = new RectangleF(row.Right - Dpi.F(70), row.Y + h / 2f - Dpi.F(13), Dpi.F(70), Dpi.F(26));
                    Theme.Fill(g, pill, Dpi.F(13), Skin.Pill);
                    Skin.TextC(g, right, Skin.F(11.5f), Skin.Ink, pill);
                    swr = pill;
                }
            }
            else if (!string.IsNullOrEmpty(right))
            {
                Font f = Skin.F(12f);
                SizeF sz = g.MeasureString(right, f, 400, StringFormat.GenericTypographic);
                Skin.TextR(g, right, f, Skin.P1,
                    new RectangleF(row.Right - sz.Width - Dpi.F(8), row.Y, sz.Width + Dpi.F(8), h));
            }

            // 分隔线
            using (Pen p = new Pen(Skin.Hair, 1f))
                g.DrawLine(p, row.X, row.Bottom, row.Right, row.Bottom);

            y += h;
            return swr;
        }

        /// <summary>主题缩略图的矩形；绘制和点击命中必须共用这一份，否则点了没反应。</summary>
        static RectangleF TileRect(RectangleF card, int i)
        {
            float sw = Dpi.F(84);
            float sh = Dpi.F(56);
            float gap = Dpi.F(18);
            return new RectangleF(card.X + Dpi.F(16) + i * (sw + gap), card.Y + Dpi.F(46), sw, sh);
        }

        public override void OnDown(PointF p)
        {
            // 主题缩略图（命中区比块本身大一圈，把下面的名字也算进去）
            if (rSkinCard.Contains(p))
            {
                for (int i = 0; i < 5; i++)
                {
                    RectangleF t = TileRect(rSkinCard, i);
                    RectangleF hit = new RectangleF(t.X - Dpi.F(6), t.Y - Dpi.F(4),
                        t.Width + Dpi.F(12), t.Height + Dpi.F(26));
                    if (!hit.Contains(p)) continue;

                    // 点的就是当前主题：什么都不用做，别白白重绘一遍
                    if (AppState.Skin == SkinKeys[i]) return;
                    AppState.Skin = SkinKeys[i];
                    Skin.SetSkin(SkinKeys[i]);
                    AppState.Save();
                    Host.Redraw();
                    return;
                }
            }

            if (rRowCustom.Contains(p))
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    cd.FullOpen = true;
                    cd.AnyColor = true;
                    cd.Color = Skin.CustomA;
                    if (cd.ShowDialog(Host) != DialogResult.OK) return;
                    Color a = cd.Color;
                    Color b = Skin.Night > .5f ? Theme.Mix(a, Color.Black, 0.26f) : Theme.Mix(a, Color.White, 0.26f);
                    Skin.SetCustom(a, b);
                    AppState.CustomA = ShellForm.ToHex(a);
                    AppState.CustomB = ShellForm.ToHex(b);
                    AppState.Skin = "custom";
                    AppState.Save();
                    Host.Redraw();
                }
                return;
            }

            if (rRowBg.Contains(p))
            {
                if (!string.IsNullOrEmpty(AppState.BgImage))
                {
                    AppState.BgImage = "";
                }
                else
                {
                    using (OpenFileDialog of = new OpenFileDialog())
                    {
                        of.Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.webp";
                        of.Title = "选择背景图片";
                        if (of.ShowDialog(Host) != DialogResult.OK) return;
                        AppState.BgImage = of.FileName;
                    }
                }
                AppState.Save();
                Host.LoadBg();
                Host.Redraw();
                return;
            }

            if (rSw1.Contains(p))
            {
                Skin.SetNight(!AppState.Night);
                AppState.Save();
                return;
            }
            if (rSw2.Contains(p))
            {
                AppState.AutoOffOnTransfer = !AppState.AutoOffOnTransfer;
                AppState.Save();
                return;
            }
            if (rSw3.Contains(p))
            {
                AppState.AutoStart = !AppState.AutoStart;
                SetAutoStart(AppState.AutoStart);
                AppState.Save();
                return;
            }
            if (rSw5.Contains(p))
            {
                AppState.Guard = !AppState.Guard;
                AppState.Save();
                if (AppState.Guard) Guard.Ensure(); else Guard.Shutdown();
                Host.Redraw();
                return;
            }
            if (rSw4.Contains(p))
            {
                if (AppState.RefreshMs == 1000) AppState.RefreshMs = 500;
                else if (AppState.RefreshMs == 500) AppState.RefreshMs = 2000;
                else AppState.RefreshMs = 1000;
                AppState.Save();
                return;
            }
        }

        void SetAutoStart(bool on)
        {
            try
            {
                RegistryKey rk = Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\Windows\\CurrentVersion\\Run", true);
                if (on)
                    rk.SetValue("QuietScreen", "\"" + Application.ExecutablePath + "\"");
                else
                    rk.DeleteValue("QuietScreen", false);
                rk.Close();
            }
            catch (Exception ex) { Log.I("autostart: " + ex.Message); }
        }

        public override void OnWheel(int delta, PointF p)
        {
            Scroll -= delta * 0.4f;
            ClampScroll();
        }
    }
}
