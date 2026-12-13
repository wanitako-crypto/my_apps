using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace IntervalTimer
{
    // オプション欄が値を読み書きする相手 (MainForm が実装する)
    public interface IOptionsHost
    {
        string GetText(string key);
        void Cycle(string key, int dir);
        float GetSlider(string key);
        void SetSlider(string key, float v, bool final);
        void Press(string key);
        bool GetToggle(string key);
        void SetToggle(string key, bool v);
    }

    public enum ItemKind { Cycler, Slider, Toggle, Button }

    public class OptionItem
    {
        public ItemKind Kind;
        public string Key;
        public string Label;
        public string Extra;      // 行の右端に付けるボタンのキー (なければ null)
        public RectangleF Row, Ctrl, ExtraRect;

        public OptionItem(ItemKind kind, string key, string label, string extra)
        {
            Kind = kind; Key = key; Label = label; Extra = extra;
        }
    }

    public class OptionSection
    {
        public string Title;
        public Color Accent;
        public List<OptionItem> Items = new List<OptionItem>();
        public RectangleF Header;

        public OptionSection(string title, Color accent) { Title = title; Accent = accent; }
        public OptionSection Add(ItemKind kind, string key, string label) { Items.Add(new OptionItem(kind, key, label, null)); return this; }
        public OptionSection Add(ItemKind kind, string key, string label, string extra) { Items.Add(new OptionItem(kind, key, label, extra)); return this; }
    }

    // 下からせり上がるオプション欄。描画も入力もすべて自前で行う。
    public class OptionsPanel
    {
        static readonly Color PanelBg = Color.FromArgb(37, 41, 50);
        static readonly Color LabelColor = Color.FromArgb(172, 179, 192);
        static readonly Color ValueColor = Color.FromArgb(240, 243, 248);
        const float OpenSec = 0.28f;

        readonly IOptionsHost host;
        public readonly List<OptionSection> Sections = new List<OptionSection>();

        float progress;     // 0=閉 1=開
        bool open;
        RectangleF full;    // 開ききったときの範囲
        float W, rh, dpi, shadowH;
        Font font;

        string hoverKey;    // 乗っている部品 (Extra ボタンは Extra のキー)
        int hoverPart;      // Cycler の左右 (-1 / +1)
        OptionItem pressItem;
        string pressKey;
        OptionItem dragItem;

        public OptionsPanel(IOptionsHost host) { this.host = host; }

        public bool IsOpen { get { return open; } }
        public bool Visible { get { return progress > 0.001f; } }
        public bool FullyOpen { get { return open && progress >= 1f; } }
        public bool Dragging { get { return dragItem != null; } }

        public void Toggle() { open = !open; ClearHover(); }
        public void Close() { open = false; ClearHover(); }

        void ClearHover() { hoverKey = null; pressItem = null; pressKey = null; dragItem = null; }

        // 開閉アニメーションを進める。動いていれば true。
        public bool Update(float dt)
        {
            float target = open ? 1f : 0f;
            if (progress == target) return false;
            float step = dt / OpenSec;
            if (progress < target) progress = Math.Min(target, progress + step);
            else progress = Math.Max(target, progress - step);
            return true;
        }

        float Ease
        {
            get
            {
                float t = progress;
                return t < 0.5f ? 4 * t * t * t : 1 - (float)Math.Pow(-2 * t + 2, 3) / 2;
            }
        }

        public float OpenAmount { get { return Ease; } }

        public RectangleF VisibleRect
        {
            get
            {
                float h = full.Height * Ease;
                return new RectangleF(full.X, full.Bottom - h, full.Width, h);
            }
        }

        // 影も含めた描き直し範囲 (開いたときの最大)
        public RectangleF PaintRect
        {
            get { return RectangleF.FromLTRB(full.Left, full.Top - shadowH - 2, full.Right, full.Bottom + 1); }
        }

        public bool Contains(Point p)
        {
            return Visible && VisibleRect.Contains(p);
        }

        // ---------------------------------------------------------------- レイアウト
        public void Layout(float width, float height, float barTop, float pad, float dpiScale, string fontName)
        {
            W = width; dpi = dpiScale;
            shadowH = 14f * dpi;
            float avail = barTop - pad * 0.6f;

            int cols = (Sections.Count > 1 && width >= height * 1.15f) ? 2 : 1;
            int[] rowsInCol = new int[cols];
            for (int s = 0; s < Sections.Count; s++) rowsInCol[s % cols] += Sections[s].Items.Count + 1;
            int maxRows = 1;
            foreach (int r in rowsInCol) maxRows = Math.Max(maxRows, r);

            float padV = pad * 0.55f;
            float rhMax = Math.Max(26f * dpi, Math.Min(height * 0.078f, 48f * dpi));
            rh = Math.Min(rhMax, (avail - padV * 2) / maxRows);
            float fullH = maxRows * rh + padV * 2;
            full = new RectangleF(0, barTop - fullH, width, fullH);

            float gap = pad * 1.4f;
            float colW = Math.Min((width - pad * 2 - gap * (cols - 1)) / cols, 560f * dpi);
            float totalW = cols * colW + gap * (cols - 1);
            float x0 = (width - totalW) / 2f;
            float[] colY = new float[cols];
            for (int c = 0; c < cols; c++) colY[c] = full.Y + padV;

            for (int s = 0; s < Sections.Count; s++)
            {
                int c = s % cols;
                float x = x0 + c * (colW + gap);
                OptionSection sec = Sections[s];
                sec.Header = new RectangleF(x, colY[c], colW, rh);
                colY[c] += rh;
                foreach (OptionItem it in sec.Items)
                {
                    it.Row = new RectangleF(x, colY[c], colW, rh);
                    float lw = colW * 0.26f;
                    float cy = colY[c] + rh * 0.13f, ch = rh * 0.74f;
                    float right = x + colW;
                    if (it.Extra != null)
                    {
                        float ew = rh * 2.2f;
                        it.ExtraRect = new RectangleF(right - ew, cy, ew, ch);
                        right -= ew + rh * 0.25f;
                    }
                    it.Ctrl = new RectangleF(x + lw, cy, right - (x + lw), ch);
                    colY[c] += rh;
                }
            }

            if (font != null) font.Dispose();
            font = new Font(fontName, Math.Max(11f * dpi, rh * 0.40f), FontStyle.Regular, GraphicsUnit.Pixel);
        }

        // ---------------------------------------------------------------- 描画
        public void Draw(Graphics g)
        {
            if (!Visible || font == null) return;
            RectangleF vis = VisibleRect;
            GraphicsState st = g.Save();

            // 上側の影
            RectangleF sr = new RectangleF(0, vis.Y - shadowH, W, shadowH);
            using (LinearGradientBrush sb = new LinearGradientBrush(RectangleF.Inflate(sr, 0, 1), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(70, 0, 0, 0), LinearGradientMode.Vertical))
                g.FillRectangle(sb, sr);

            g.IntersectClip(vis);
            using (Brush bg = new SolidBrush(PanelBg)) g.FillRectangle(bg, vis);
            using (Pen line = new Pen(Color.FromArgb(28, 255, 255, 255), 1f)) g.DrawLine(line, vis.X, vis.Y + 0.5f, vis.Right, vis.Y + 0.5f);

            g.TranslateTransform(0, vis.Y - full.Y);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            foreach (OptionSection sec in Sections)
            {
                DrawHeader(g, sec);
                foreach (OptionItem it in sec.Items) DrawItem(g, sec, it);
            }
            g.Restore(st);
        }

        void DrawHeader(Graphics g, OptionSection sec)
        {
            RectangleF r = sec.Header;
            SizeF ts = g.MeasureString(sec.Title, font);
            float ty = r.Y + (r.Height - ts.Height) / 2f;
            using (Brush b = new SolidBrush(sec.Accent)) g.DrawString(sec.Title, font, b, r.X, ty);
            using (Pen p = new Pen(Color.FromArgb(60, sec.Accent), Math.Max(1f, dpi)))
                g.DrawLine(p, r.X + ts.Width + rh * 0.3f, r.Y + r.Height / 2f, r.Right, r.Y + r.Height / 2f);
        }

        void DrawItem(Graphics g, OptionSection sec, OptionItem it)
        {
            // ラベル
            using (Brush lb = new SolidBrush(LabelColor))
                DrawTextLeft(g, it.Label, lb, new RectangleF(it.Row.X, it.Row.Y, it.Ctrl.X - it.Row.X - rh * 0.2f, it.Row.Height));

            bool hov = hoverKey == it.Key;
            RectangleF c = it.Ctrl;
            switch (it.Kind)
            {
                case ItemKind.Cycler: DrawCycler(g, it, hov); break;
                case ItemKind.Slider: DrawSlider(g, sec, it, hov); break;
                case ItemKind.Toggle: DrawToggle(g, sec, it, hov); break;
                case ItemKind.Button: DrawButton(g, c, host.GetText(it.Key), hov, false); break;
            }
            if (it.Extra != null)
                DrawButton(g, it.ExtraRect, host.GetText(it.Extra), hoverKey == it.Extra, true);
        }

        void DrawCycler(Graphics g, OptionItem it, bool hov)
        {
            RectangleF c = it.Ctrl;
            using (GraphicsPath p = RoundRect(c, c.Height * 0.22f))
            using (Brush b = new SolidBrush(Color.FromArgb(hov ? 20 : 11, 255, 255, 255)))
                g.FillPath(b, p);

            float s = c.Height * 0.18f;
            float cy = c.Y + c.Height / 2f;
            float pw = Math.Max(1.5f, 1.6f * dpi);
            for (int side = -1; side <= 1; side += 2)
            {
                bool on = hov && hoverPart == side;
                float cx = side < 0 ? c.X + c.Height * 0.45f : c.Right - c.Height * 0.45f;
                using (Pen p = new Pen(on ? ValueColor : Color.FromArgb(120, 127, 140), pw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLines(p, new PointF[] {
                        new PointF(cx - side * s * 0.5f, cy - s), new PointF(cx + side * s * 0.5f, cy), new PointF(cx - side * s * 0.5f, cy + s) });
                }
            }
            using (Brush vb = new SolidBrush(ValueColor))
                DrawTextCenter(g, host.GetText(it.Key), vb, RectangleF.Inflate(c, -c.Height * 0.9f, 0));
        }

        // スライダーの溝の左右端
        void SliderTrack(OptionItem it, out float x0, out float x1)
        {
            RectangleF c = it.Ctrl;
            float valW = rh * 1.7f;
            x0 = c.X + c.Height * 0.25f;
            x1 = c.Right - valW;
        }

        void DrawSlider(Graphics g, OptionSection sec, OptionItem it, bool hov)
        {
            RectangleF c = it.Ctrl;
            float x0, x1;
            SliderTrack(it, out x0, out x1);
            float v = Math.Max(0f, Math.Min(1f, host.GetSlider(it.Key)));
            float cy = c.Y + c.Height / 2f;
            float th = Math.Max(3f, 4f * dpi);
            float kx = x0 + (x1 - x0) * v;
            using (GraphicsPath p = RoundRect(new RectangleF(x0, cy - th / 2f, x1 - x0, th), th / 2f))
            using (Brush b = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
                g.FillPath(b, p);
            if (kx - x0 > 1)
                using (GraphicsPath p = RoundRect(new RectangleF(x0, cy - th / 2f, kx - x0, th), th / 2f))
                using (Brush b = new SolidBrush(sec.Accent))
                    g.FillPath(b, p);
            float kr = c.Height * ((hov || dragItem == it) ? 0.26f : 0.22f);
            using (Brush b = new SolidBrush(ValueColor))
                g.FillEllipse(b, kx - kr, cy - kr, kr * 2, kr * 2);
            using (Brush vb = new SolidBrush(ValueColor))
            {
                RectangleF vr = new RectangleF(x1 + rh * 0.3f, c.Y, c.Right - x1 - rh * 0.3f, c.Height);
                DrawTextLeft(g, host.GetText(it.Key), vb, vr);
            }
        }

        void DrawToggle(Graphics g, OptionSection sec, OptionItem it, bool hov)
        {
            RectangleF c = it.Ctrl;
            bool on = host.GetToggle(it.Key);
            float h = c.Height * 0.72f, w = h * 1.85f;
            RectangleF pill = new RectangleF(c.X, c.Y + (c.Height - h) / 2f, w, h);
            using (GraphicsPath p = RoundRect(pill, h / 2f))
            using (Brush b = new SolidBrush(on ? sec.Accent : Color.FromArgb(hov ? 70 : 52, 255, 255, 255)))
                g.FillPath(b, p);
            float kr = h * 0.38f;
            float kx = on ? pill.Right - h / 2f : pill.X + h / 2f;
            using (Brush b = new SolidBrush(on ? Color.FromArgb(30, 33, 40) : ValueColor))
                g.FillEllipse(b, kx - kr, pill.Y + h / 2f - kr, kr * 2, kr * 2);
            using (Brush vb = new SolidBrush(on ? ValueColor : LabelColor))
                DrawTextLeft(g, host.GetText(it.Key), vb, new RectangleF(pill.Right + rh * 0.3f, c.Y, c.Right - pill.Right - rh * 0.3f, c.Height));
        }

        void DrawButton(Graphics g, RectangleF r, string text, bool hov, bool center)
        {
            using (GraphicsPath p = RoundRect(r, r.Height * 0.22f))
            {
                using (Brush b = new SolidBrush(Color.FromArgb(hov ? 30 : 14, 255, 255, 255)))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(hov ? 90 : 50, 255, 255, 255), Math.Max(1f, dpi)))
                    g.DrawPath(pen, p);
            }
            using (Brush vb = new SolidBrush(ValueColor))
            {
                if (center) DrawTextCenter(g, text, vb, r);
                else DrawTextLeft(g, text, vb, RectangleF.Inflate(r, -r.Height * 0.4f, 0));
            }
        }

        void DrawTextLeft(Graphics g, string text, Brush b, RectangleF r)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, b, r, sf);
            }
        }

        void DrawTextCenter(Graphics g, string text, Brush b, RectangleF r)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, b, r, sf);
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            rad = Math.Max(0.5f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2f));
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------------------------------------------------------------- 入力
        // 点の下にある部品を探す。key には Extra ボタンならそのキーが入る。
        OptionItem HitItem(Point pt, out string key, out int part)
        {
            key = null; part = 0;
            if (!FullyOpen) return null;
            foreach (OptionSection sec in Sections)
                foreach (OptionItem it in sec.Items)
                {
                    if (it.Extra != null && it.ExtraRect.Contains(pt)) { key = it.Extra; return it; }
                    RectangleF c = it.Ctrl;
                    if (RectangleF.Inflate(c, 0, rh * 0.1f).Contains(pt))
                    {
                        key = it.Key;
                        if (it.Kind == ItemKind.Cycler) part = pt.X < c.X + c.Width / 2f ? -1 : 1;
                        return it;
                    }
                }
            return null;
        }

        public bool IsOverControl(Point pt)
        {
            string k; int p;
            return HitItem(pt, out k, out p) != null;
        }

        // 再描画が必要なら true
        public bool MouseMove(Point pt)
        {
            if (dragItem != null)
            {
                SetSliderFromX(dragItem, pt.X, false);
                return true;
            }
            string k; int p;
            HitItem(pt, out k, out p);
            if (k != hoverKey || p != hoverPart)
            {
                hoverKey = k; hoverPart = p;
                return true;
            }
            return false;
        }

        public void MouseLeave()
        {
            hoverKey = null;
        }

        public bool MouseDown(Point pt)
        {
            string k; int p;
            OptionItem it = HitItem(pt, out k, out p);
            pressItem = it; pressKey = k;
            if (it != null && it.Kind == ItemKind.Slider && k == it.Key)
            {
                dragItem = it;
                SetSliderFromX(it, pt.X, false);
                return true;
            }
            return false;
        }

        public bool MouseUp(Point pt)
        {
            if (dragItem != null)
            {
                OptionItem d = dragItem;
                dragItem = null;
                SetSliderFromX(d, pt.X, true);
                return true;
            }
            string k; int p;
            OptionItem it = HitItem(pt, out k, out p);
            bool same = it != null && it == pressItem && k == pressKey;
            pressItem = null; pressKey = null;
            if (!same) return false;

            if (k != it.Key) { host.Press(k); return true; }   // 右端のボタン
            switch (it.Kind)
            {
                case ItemKind.Cycler: host.Cycle(k, p); break;
                case ItemKind.Toggle: host.SetToggle(k, !host.GetToggle(k)); break;
                case ItemKind.Button: host.Press(k); break;
            }
            return true;
        }

        public bool Wheel(Point pt, int steps)
        {
            string k; int p;
            OptionItem it = HitItem(pt, out k, out p);
            if (it == null || k != it.Key) return false;
            if (it.Kind == ItemKind.Cycler)
            {
                int dir = steps > 0 ? 1 : -1;
                for (int i = 0; i < Math.Abs(steps); i++) host.Cycle(k, dir);
                return true;
            }
            if (it.Kind == ItemKind.Slider)
            {
                host.SetSlider(k, Math.Max(0f, Math.Min(1f, host.GetSlider(k) + steps * 0.05f)), true);
                return true;
            }
            return false;
        }

        void SetSliderFromX(OptionItem it, float x, bool final)
        {
            float x0, x1;
            SliderTrack(it, out x0, out x1);
            float v = (x - x0) / Math.Max(1f, x1 - x0);
            host.SetSlider(it.Key, Math.Max(0f, Math.Min(1f, v)), final);
        }
    }
}
