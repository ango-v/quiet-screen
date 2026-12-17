using System.Drawing;

namespace QuietScreen
{
    public sealed partial class MainForm
    {
        void LayoutAll()
        {
            rIcon    = new RectangleF(Dpi.F(24), Dpi.F(21), Dpi.F(32), Dpi.F(32));
            rTitle   = new RectangleF(Dpi.F(67), Dpi.F(12), Dpi.F(240), Dpi.F(34));
            rTheme   = new RectangleF(Dpi.F(318), Dpi.F(26), Dpi.F(22), Dpi.F(22));
            rClose   = new RectangleF(Dpi.F(378), Dpi.F(26), Dpi.F(22), Dpi.F(22));
            rMin     = new RectangleF(Dpi.F(348), Dpi.F(26), Dpi.F(22), Dpi.F(22));
            rSeg     = new RectangleF(Dpi.F(24), Dpi.F(88), Dpi.F(372), Dpi.F(40));
            rCard    = new RectangleF(Dpi.F(24), Dpi.F(144), Dpi.F(372), Dpi.F(226));
            rPicker  = new RectangleF(Dpi.F(34), Dpi.F(152), Dpi.F(352), Dpi.F(210));
            rHint    = new RectangleF(Dpi.F(24), Dpi.F(380), Dpi.F(372), Dpi.F(18));
            rLockText = new RectangleF(Dpi.F(40), Dpi.F(410), Dpi.F(248), Dpi.F(28));
            rAfter   = new RectangleF(Dpi.F(300), Dpi.F(410), Dpi.F(96), Dpi.F(28));
            rBtn     = new RectangleF(Dpi.F(24), Dpi.F(452), Dpi.F(372), Dpi.F(56));
            rStatus  = new RectangleF(Dpi.F(24), Dpi.F(524), Dpi.F(372), Dpi.F(18));
        }
    }
}
