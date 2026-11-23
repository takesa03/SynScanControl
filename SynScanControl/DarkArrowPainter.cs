using System;
using System.Drawing;
using System.Windows.Forms;

namespace SynScanControl
{
    /// <summary>
    /// コンボボックスの▼ボタンと NumericUpDown の上下ボタンを、標準描画の後に暗い色で描き直す。
    /// どちらも WinForms が明るいシステム色で描くため、WM_PAINT の後で上から塗る。
    /// </summary>
    internal sealed class DarkArrowPainter : NativeWindow
    {
        private const int WM_PAINT = 0x000F;
        private readonly Control control;
        private readonly bool isCombo;

        private DarkArrowPainter(Control c, bool combo)
        {
            control = c;
            isCombo = combo;
            if (c.IsHandleCreated) AssignHandle(c.Handle);
            c.HandleCreated += (s, e) => AssignHandle(c.Handle);
            c.HandleDestroyed += (s, e) => ReleaseHandle();
            c.EnabledChanged += (s, e) => c.Invalidate();
        }

        public static void Attach(Control c, bool combo) { new DarkArrowPainter(c, combo); }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != WM_PAINT) return;
            try
            {
                using (var g = Graphics.FromHwnd(Handle))
                {
                    if (isCombo) PaintCombo(g); else PaintSpin(g);
                }
            }
            catch (Exception) { }
        }

        private bool Active
        {
            get
            {
                var nu = control.Parent as NumericUpDown;
                return control.Enabled && !(nu != null && nu.ReadOnly);
            }
        }

        private void PaintCombo(Graphics g)
        {
            var rc = control.ClientRectangle;
            int w = SystemInformation.HorizontalScrollBarArrowWidth + 2;
            var r = new Rectangle(rc.Right - w, rc.Top, w, rc.Height);
            using (var b = new SolidBrush(DarkTheme.ButtonBack)) g.FillRectangle(b, r);
            using (var p = new Pen(DarkTheme.Border))
            {
                g.DrawRectangle(p, rc.Left, rc.Top, rc.Width - 1, rc.Height - 1);
                g.DrawLine(p, r.Left, r.Top, r.Left, r.Bottom - 1);
            }
            DrawTriangle(g, r, false, control.Enabled);
        }

        private void PaintSpin(Graphics g)
        {
            var rc = control.ClientRectangle;
            int h = rc.Height / 2;
            var up = new Rectangle(rc.Left, rc.Top, rc.Width, h);
            var down = new Rectangle(rc.Left, rc.Top + h, rc.Width, rc.Height - h);
            using (var b = new SolidBrush(DarkTheme.ButtonBack)) g.FillRectangle(b, rc);
            using (var p = new Pen(DarkTheme.Border))
            {
                g.DrawLine(p, rc.Left, rc.Top, rc.Left, rc.Bottom - 1);
                g.DrawLine(p, rc.Left, down.Top, rc.Right - 1, down.Top);
            }
            DrawTriangle(g, up, true, Active);
            DrawTriangle(g, down, false, Active);
        }

        private static void DrawTriangle(Graphics g, Rectangle r, bool upward, bool enabled)
        {
            int cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2;
            int s = Math.Max(2, Math.Min(4, Math.Min(r.Width, r.Height) / 3));
            Point[] pts = upward
                ? new[] { new Point(cx - s, cy + s / 2 + 1), new Point(cx + s + 1, cy + s / 2 + 1), new Point(cx, cy - s / 2 - 1) }
                : new[] { new Point(cx - s, cy - s / 2), new Point(cx + s + 1, cy - s / 2), new Point(cx, cy + s / 2 + 1) };
            using (var b = new SolidBrush(enabled ? DarkTheme.Fore : DarkTheme.Disabled)) g.FillPolygon(b, pts);
        }
    }
}
