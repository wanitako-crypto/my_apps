using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IntervalTimer
{
    // メーター2本だけを細く表示する小さなウィンドウ。
    // 枠なし・常に手前・タスクバーに出さない・半透明・クリックは下のウィンドウへ通り抜ける。
    public class MiniMeterForm : Form
    {
        const int WS_EX_LAYERED = 0x00080000;
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOPMOST = 0x00000008;

        // この色の所は透明になる (メーターの間のすき間)
        static readonly Color KeyColor = Color.FromArgb(255, 0, 255);
        static readonly Color TrackColor = Color.FromArgb(22, 25, 31);

        readonly Color[] accent;
        readonly float[] fillPx = new float[] { -1, -1 };   // 塗る幅 (1/8 ピクセル単位で丸める)
        int active = -1;
        bool single;
        int thick = 4, gap = 2;

        public MiniMeterForm(Color[] accent)
        {
            this.accent = accent;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = KeyColor;
            TransparencyKey = KeyColor;
            Opacity = 0.7;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        // 位置と大きさを決める。pos: 0〜5 (上端の左・中央・右、下端の左・中央・右)
        public void ApplyLayout(Screen screen, int pos, int widthPct, int thickPx, double opacity, bool singleBar)
        {
            thick = Math.Max(1, thickPx);
            gap = Math.Max(1, thick / 2);
            single = singleBar;
            Rectangle wa = screen.WorkingArea;
            int w = Math.Max(20, wa.Width * widthPct / 100);
            int h = single ? thick : thick * 2 + gap;
            int x;
            switch (pos % 3)
            {
                case 0: x = wa.Left; break;
                case 2: x = wa.Right - w; break;
                default: x = wa.Left + (wa.Width - w) / 2; break;
            }
            int y = pos < 3 ? wa.Top : wa.Bottom - h;
            Bounds = new Rectangle(x, y, w, h);
            Opacity = Math.Max(0.1, Math.Min(1.0, opacity));
            fillPx[0] = fillPx[1] = -1;
            Invalidate();
        }

        // 残りの割合を渡す。見た目が変わるときだけ描き直す。
        public void UpdateMeters(double f1, double f2, int activeIndex, bool singleBar)
        {
            int w = ClientSize.Width;
            float p1 = Quantize(w * Math.Max(0, Math.Min(1, f1)));
            float p2 = Quantize(w * Math.Max(0, Math.Min(1, f2)));
            if (p1 != fillPx[0] || p2 != fillPx[1] || activeIndex != active || singleBar != single)
            {
                // 変わった所だけ描き直す (先端のまわり)
                if (activeIndex == active && singleBar == single && fillPx[0] >= 0)
                {
                    InvalidateSpan(0, fillPx[0], p1);
                    InvalidateSpan(1, fillPx[1], p2);
                }
                else Invalidate();
                fillPx[0] = p1; fillPx[1] = p2; active = activeIndex;
            }
        }

        static float Quantize(double px)
        {
            return (float)(Math.Round(px * 8.0) / 8.0);
        }

        void InvalidateSpan(int bar, float a, float b)
        {
            if (a == b) return;
            int x0 = (int)Math.Floor(Math.Min(a, b)) - 1;
            int x1 = (int)Math.Ceiling(Math.Max(a, b)) + 1;
            Invalidate(new Rectangle(x0, bar * (thick + gap), x1 - x0, thick));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(KeyColor);
            int w = ClientSize.Width;
            int bars = single ? 1 : 2;
            for (int i = 0; i < bars; i++)
            {
                int y = i * (thick + gap);
                using (Brush tb = new SolidBrush(TrackColor))
                    g.FillRectangle(tb, 0, y, w, thick);
                float fw = Math.Max(0f, fillPx[i]);
                if (fw <= 0) continue;
                Color c = (i == active) ? accent[i] : Dim(accent[i]);
                int full = (int)Math.Floor(fw);
                float frac = fw - full;
                if (full > 0)
                    using (Brush fb = new SolidBrush(c))
                        g.FillRectangle(fb, 0, y, full, thick);
                // 先端の1列は、進み具合に合わせて溝の色と混ぜる (1ピクセル未満の動きを見せる)
                if (frac > 0.01f)
                    using (Brush eb = new SolidBrush(Mix(TrackColor, c, frac)))
                        g.FillRectangle(eb, full, y, 1, thick);
            }
        }

        static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        static Color Dim(Color c)
        {
            return Color.FromArgb(c.R * 45 / 100 + 20, c.G * 45 / 100 + 20, c.B * 45 / 100 + 22);
        }

        // ほかの「常に手前」のウィンドウに隠されたときのため、ときどき最前面へ戻す
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;

        public void ReassertTopMost()
        {
            if (!IsHandleCreated || !Visible) return;
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
        }
    }
}
