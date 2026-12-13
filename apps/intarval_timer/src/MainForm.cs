using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace IntervalTimer
{
    public class MainForm : Form, IOptionsHost
    {
        // ---- 配色 ----
        static readonly Color BgColor = Color.FromArgb(30, 33, 40);
        static readonly Color TextBright = Color.FromArgb(244, 246, 250);
        static readonly Color TextDim = Color.FromArgb(150, 157, 170);    // 動いていない側の数字
        static readonly Color TextFaint = Color.FromArgb(118, 125, 138);  // 単位・補足
        static readonly Color UnitBright = Color.FromArgb(185, 192, 204);
        static readonly Color HintColor = Color.FromArgb(160, 166, 178);  // 下の説明文
        static readonly Color[] Accent = new Color[] {
            Color.FromArgb(79, 209, 197),   // タイマー1: 青緑
            Color.FromArgb(246, 173, 85)    // タイマー2: 琥珀
        };

        const string DigitFontName = "Segoe UI Light";
        const string UiFontName = "Yu Gothic UI";

        // ---- アニメーションの長さ (秒) ----
        const double DigitAnimDur = 0.40;   // 数字の切り替わり
        const double BlendTau = 0.22;       // 強調の色の移り変わり
        const double MeterTau = 0.14;       // メーターの満タンへの戻り
        const double GlowTau = 0.45;        // 切り替え時の光の減衰
        const double GlowLen = 1.4;

        const int FastInterval = 30;   // 動作中・アニメーション中 (約 30 fps)
        const int IdleInterval = 250;  // 停止中
        const int MinInterval = 100;   // 最小化中で動作中 (描画なし)

        readonly TimerEngine engine;
        readonly Timer frameTimer;
        readonly Settings settings;
        readonly Stopwatch clock = Stopwatch.StartNew();
        float dpi = 1f;

        // ---- レイアウト (Layout2() で計算) ----
        RectangleF[] rowRects = new RectangleF[2];
        RectangleF[] panelRects = new RectangleF[2];
        RectangleF[] meterRects = new RectangleF[2];
        RectangleF[] digitRects = new RectangleF[2];
        RectangleF[][] fieldRects = new RectangleF[][] { new RectangleF[3], new RectangleF[3] };
        RectangleF resetRect;
        RectangleF hintRect;
        Font bigFont, unitFont, labelFont, hintFont;
        float digitW, unitW, gapS, gapL, bigAscent, unitAscent;
        float[] charW = new float[10];

        // ---- アニメーションの状態 ----
        double lastFrameT;
        float[] blend = new float[2];        // 0=控えめ 1=強調
        double[] glowT = new double[] { -100, -100 };
        float[] meterDisp = new float[] { 1f, 1f };
        float[] lastMeterFw = new float[2];
        bool[] wasAnimating = new bool[2];
        bool digitAnimating;
        string[] shownDigits = new string[2];
        int[] shownTotal = new int[2];
        char[][] prevDigits = new char[][] { new char[6], new char[6] };
        double[][] digitT = new double[][] { new double[6], new double[6] };
        int[][] digitDir = new int[][] { new int[6], new int[6] };

        // ---- 入力 ----
        int hoverRow = -1, hoverField = -1;
        bool hoverReset, hoverGear;
        int wheelAccum;

        // ---- アラームとオプション ----
        readonly AlarmPlayer alarm;
        readonly OptionsPanel options;
        RectangleF gearRect;
        // 音はタイマーごと ([0]=タイマー1 が終わったとき、[1]=タイマー2 が終わったとき)
        string[] soundIds = new string[] { "chime", "marimba" };   // 内蔵の音
        bool[] useFiles = new bool[2];                              // ユーザーのファイルを使うか
        string[] alarmFiles = new string[] { "", "" };
        int previewIndex;              // 試聴しているのはどちらの音か
        int alarmCount = 2;
        int alarmMaxSec = 0;           // 0 = 最後まで
        bool previewing;               // 試聴中か (アラーム本番と区別する)
        // ---- ミニメーター ----
        MiniMeterForm mini;
        bool miniOn;
        int miniPos = 4;               // 0〜5 (MiniPosNames の順)
        int miniWidth = 25;            // 画面幅に対する %
        int miniThick = 4;             // px (96dpi 換算)
        double miniOpacity = 0.7;
        Screen miniScreen;
        double lastTopmostT;
        static readonly string[] MiniPosNames = new string[] { "上端・左", "上端・中央", "上端・右", "下端・左", "下端・中央", "下端・右" };
        static readonly int[] MiniWidthChoices = new int[] { 10, 15, 20, 25, 33, 50, 75, 100 };
        static readonly int[] MiniThickChoices = new int[] { 2, 3, 4, 6, 8, 10, 12, 16 };

        static readonly int[] CountChoices = new int[] { 1, 2, 3, 4, 5, 10 };
        static readonly int[] MaxSecChoices = new int[] { 0, 3, 5, 10, 20, 30, 60 };

        public MainForm()
        {
            Text = "インターバルタイマー";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = BgColor;
            ForeColor = TextBright;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);

            using (Graphics g = CreateGraphics()) dpi = g.DpiX / 96f;

            // ダブルバッファ用の画像を毎回作り直さず使い回す (既定では 225x96 を超えると毎回作る)
            Rectangle vs = SystemInformation.VirtualScreen;
            BufferedGraphicsManager.Current.MaximumBuffer = new Size(vs.Width + 1, vs.Height + 1);
            ClientSize = new Size((int)(720 * dpi), (int)(460 * dpi));
            MinimumSize = new Size((int)(380 * dpi), (int)(300 * dpi));

            settings = Settings.Load();
            engine = new TimerEngine(settings.GetInt("timer1", 5 * 60), settings.GetInt("timer2", 60));
            engine.PhaseFinished += OnPhaseFinished;

            alarm = new AlarmPlayer();
            alarm.StateChanged += OnAlarmStateChanged;
            LoadAlarmSettings();

            options = new OptionsPanel(this);
            options.Sections.Add(new OptionSection("アラーム", Accent[0])
                .Add(ItemKind.Cycler, "sound1", "タイマー1", "preview1")
                .Add(ItemKind.Button, "file1", "　ファイル")
                .Add(ItemKind.Cycler, "sound2", "タイマー2", "preview2")
                .Add(ItemKind.Button, "file2", "　ファイル")
                .Add(ItemKind.Slider, "volume", "音量")
                .Add(ItemKind.Cycler, "count", "回数")
                .Add(ItemKind.Cycler, "maxlen", "長さ"));
            options.Sections.Add(new OptionSection("ミニメーター", Accent[1])
                .Add(ItemKind.Toggle, "mini.on", "表示")
                .Add(ItemKind.Cycler, "mini.pos", "位置")
                .Add(ItemKind.Cycler, "mini.width", "幅")
                .Add(ItemKind.Cycler, "mini.thick", "太さ")
                .Add(ItemKind.Slider, "mini.opacity", "不透明度"));
            LoadMiniSettings();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            RestoreWindowBounds();

            // アニメーションの初期状態 (起動時は動かさない)
            for (int i = 0; i < 2; i++)
            {
                blend[i] = engine.Active == i ? 1f : 0f;
                meterDisp[i] = MeterTarget(i);
                shownTotal[i] = DisplaySeconds(i);
                shownDigits[i] = Format6(shownTotal[i]);
                for (int p = 0; p < 6; p++) digitT[i][p] = -100;
            }

            frameTimer = new Timer();
            frameTimer.Interval = IdleInterval;
            frameTimer.Tick += OnFrame;
            frameTimer.Start();

            Layout2();
        }

        // ---------------------------------------------------------------- 時間の進行
        void OnFrame(object sender, EventArgs e)
        {
            StepFrame();
        }

        void StepFrame()
        {
            engine.Tick();
            CheckMiniBars();
            UpdateMini();
            UpdateTitle();
            bool minimized = WindowState == FormWindowState.Minimized;
            if (minimized)
            {
                // 最小化中: メイン画面は描かない。ミニメーターが出ていればなめらかに動かす
                int wantMin = !engine.Running ? IdleInterval
                            : (mini != null && mini.Visible) ? FastInterval : MinInterval;
                if (frameTimer.Interval != wantMin) frameTimer.Interval = wantMin;
                return;
            }

            double now = clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.1, Math.Max(0.0, now - lastFrameT));
            lastFrameT = now;

            // 描き直しは必要な範囲だけにする (CPU 節約)
            bool any = false;
            digitAnimating = false;
            for (int i = 0; i < 2; i++)
            {
                bool animating = UpdateRow(i, now, dt);
                float fw = meterRects[i].Width * meterDisp[i];
                if (animating)
                {
                    // 色の移り変わり・光・メーターの戻り: 行全体
                    any = true;
                    InvalidateF(RowPaintRect(i));
                    lastMeterFw[i] = fw;
                }
                else if (Math.Abs(fw - lastMeterFw[i]) >= 0.2f)
                {
                    // メーターの先端のまわりだけ
                    InvalidateF(MeterEdgeRect(i, lastMeterFw[i], fw));
                    lastMeterFw[i] = fw;
                }
                else if (wasAnimating[i] && !animating)
                {
                    // アニメーションの最後の1枚を確実に描く
                    InvalidateF(RowPaintRect(i));
                    lastMeterFw[i] = fw;
                }
                wasAnimating[i] = animating;
            }
            // オプション欄の開閉
            if (options.Update(dt))
            {
                Invalidate(Rectangle.Ceiling(options.PaintRect));
                Invalidate(Rectangle.Ceiling(RectangleF.Inflate(gearRect, 2, 2)));
                any = true;
            }

            int want = (any || digitAnimating || engine.Running) ? FastInterval : IdleInterval;
            if (frameTimer.Interval != want) frameTimer.Interval = want;
        }

        // タイトル (タスクバー) に残り時間を出す。止まって満タンのときはアプリ名だけ。
        const string AppTitle = "インターバルタイマー";
        void UpdateTitle()
        {
            string t;
            if (!engine.Running && engine.IsFresh && engine.Active == 0)
                t = AppTitle;
            else
            {
                int sec = engine.RemainingSecondsCeil;
                int h = sec / 3600, m = (sec / 60) % 60, s = sec % 60;
                string time = h > 0 ? h + ":" + m.ToString("00") + ":" + s.ToString("00") : m + ":" + s.ToString("00");
                t = time + "  タイマー" + (engine.Active + 1) + (engine.Running ? "" : " (一時停止)") + " - " + AppTitle;
            }
            if (Text != t) Text = t;
        }

        // 開いたオプション欄に完全に隠れている所は描き直さない
        void InvalidateF(RectangleF r)
        {
            if (options.FullyOpen && options.VisibleRect.Contains(r)) return;
            Invalidate(Rectangle.Ceiling(r));
        }

        // 操作直後にすぐアニメーションを始める
        void Kick()
        {
            if (frameTimer.Interval != FastInterval) frameTimer.Interval = FastInterval;
            StepFrame();
            Invalidate();
        }

        // 1行ぶんのアニメーション状態を進める。まだ動きがあれば true。
        bool UpdateRow(int i, double now, float dt)
        {
            bool anim = false;

            // 強調の色
            float target = engine.Active == i ? 1f : 0f;
            float k = 1f - (float)Math.Exp(-dt / BlendTau);
            blend[i] += (target - blend[i]) * k;
            if (Math.Abs(target - blend[i]) < 0.003f) blend[i] = target; else anim = true;

            // 切り替えの光
            if (now - glowT[i] < GlowLen) anim = true;

            // メーター: 減るときは正確に追い、増えるとき (満タンに戻る・ホイール) はなめらかに
            float mt = MeterTarget(i);
            if (engine.Running && engine.Active == i && mt <= meterDisp[i]) meterDisp[i] = mt;
            else
            {
                float km = 1f - (float)Math.Exp(-dt / MeterTau);
                meterDisp[i] += (mt - meterDisp[i]) * km;
                if (Math.Abs(mt - meterDisp[i]) < 0.001f) meterDisp[i] = mt; else anim = true;
            }

            // 数字の切り替わり
            int total = DisplaySeconds(i);
            string s = Format6(total);
            if (s != shownDigits[i])
            {
                int dir = total < shownTotal[i] ? -1 : 1;
                for (int p = 0; p < 6; p++)
                {
                    if (s[p] != shownDigits[i][p])
                    {
                        prevDigits[i][p] = shownDigits[i][p];
                        digitT[i][p] = now;
                        digitDir[i][p] = dir;
                    }
                }
                shownDigits[i] = s;
                shownTotal[i] = total;
            }
            // 動いている数字は、その1文字の範囲だけ描き直す
            for (int p = 0; p < 6; p++)
            {
                if (now - digitT[i][p] < DigitAnimDur + 0.05)
                {
                    InvalidateF(DigitCell(i, p));
                    digitAnimating = true;
                }
            }

            return anim;
        }

        float MeterTarget(int i)
        {
            if (engine.GetDuration(i) <= 0) return 0f;
            return (float)engine.Fraction(i);
        }

        int DisplaySeconds(int i)
        {
            return engine.Active == i ? engine.RemainingSecondsCeil : engine.GetDuration(i);
        }

        static string Format6(int sec)
        {
            int hh = sec / 3600, mm = (sec / 60) % 60, ss = sec % 60;
            return hh.ToString("00") + mm.ToString("00") + ss.ToString("00");
        }

        float Glow(int i, double now)
        {
            double age = now - glowT[i];
            if (age < 0 || age > GlowLen) return 0f;
            double rise = Math.Min(1.0, age / 0.08);
            return (float)(rise * Math.Exp(-age / GlowTau));
        }

        void OnPhaseFinished(object sender, PhaseEventArgs e)
        {
            previewing = false;
            alarm.Play(CurrentSoundPath(e.FinishedIndex), alarmCount, alarmMaxSec);   // 終わった側の音
            glowT[engine.Active] = clock.Elapsed.TotalSeconds;
            Kick();
        }

        void TogglePlay()
        {
            // 通常タイマーが終わってアラームが鳴っているときは、まず音を止めるだけ
            if (alarm.IsPlaying && !previewing && !engine.Running)
            {
                alarm.Stop();
                Kick();
                return;
            }
            engine.Toggle();
            if (!engine.Running) alarm.Stop();   // 一時停止したら音も止める
            Kick();
        }

        void ResetTimer()
        {
            engine.Reset();
            alarm.Stop();
            Kick();
        }

        // ---------------------------------------------------------------- レイアウト
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Layout2();
            Invalidate();
        }

        void Layout2()
        {
            float W = ClientSize.Width, H = ClientSize.Height;
            if (W < 20 || H < 20) return;

            float pad = Math.Max(12f * dpi, Math.Min(W, H) * 0.05f);
            float barH = Math.Max(26f * dpi, H * 0.085f);
            float gap = pad * 0.9f;
            float rowH = (H - pad * 2 - barH - gap) / 2f;
            for (int i = 0; i < 2; i++)
            {
                rowRects[i] = new RectangleF(pad, pad + i * (rowH + gap), W - pad * 2, rowH);
                panelRects[i] = RectangleF.Inflate(rowRects[i], pad * 0.5f, pad * 0.38f);
            }

            // 数字の大きさ: 行の高さと横幅の両方に収まる大きさ
            float size = rowH * 0.44f;
            float total = MeasureDigits(size);
            float maxW = (W - pad * 2) * 0.94f;
            if (total > maxW) { size *= maxW / total; MeasureDigits(size); }

            float lblSize = Math.Max(10f * dpi, Math.Min(rowH * 0.11f, W * 0.03f));
            ReplaceFont(ref labelFont, new Font(UiFontName, lblSize, FontStyle.Regular, GraphicsUnit.Pixel));
            ReplaceFont(ref hintFont, new Font(UiFontName, Math.Max(11f * dpi, Math.Min(barH * 0.42f, W * 0.022f)), FontStyle.Regular, GraphicsUnit.Pixel));

            float digitsTotal = 6 * digitW + 3 * (gapS + unitW) + 2 * gapL;
            for (int i = 0; i < 2; i++)
            {
                RectangleF r = rowRects[i];

                float mh = Math.Max(6f * dpi, rowH * 0.085f);
                meterRects[i] = new RectangleF(r.X, r.Bottom - mh, r.Width, mh);

                float cy = r.Y + r.Height * 0.47f;
                float h = bigFont.Size * 0.95f;
                digitRects[i] = new RectangleF(r.X + (r.Width - digitsTotal) / 2f, cy - h / 2f, digitsTotal, h);

                // 桁ごとのホイール範囲 (隙間なく並べ、両端は少し外まで広げる)
                float fw = 2 * digitW + gapS + unitW;
                float ext = h * 0.25f;
                for (int k = 0; k < 3; k++)
                {
                    float fx = digitRects[i].X + k * (fw + gapL);
                    float left = (k == 0) ? ext : gapL / 2f;
                    float right = (k == 2) ? ext : gapL / 2f;
                    fieldRects[i][k] = new RectangleF(fx - left, digitRects[i].Y - h * 0.2f, fw + left + right, h * 1.4f);
                }
            }

            float by = H - barH;
            float rs = barH * 0.9f;
            resetRect = new RectangleF(pad * 0.6f, by + (barH - rs) / 2f - pad * 0.15f, rs * 3.4f, rs);
            gearRect = new RectangleF(W - pad * 0.6f - rs, resetRect.Y, rs, rs);
            hintRect = RectangleF.FromLTRB(resetRect.Right + pad, resetRect.Y, gearRect.X - pad * 0.6f, resetRect.Bottom);

            if (options != null)
                options.Layout(W, H, resetRect.Y - pad * 0.25f, pad, dpi, UiFontName);
        }

        float MeasureDigits(float size)
        {
            ReplaceFont(ref bigFont, new Font(DigitFontName, size, FontStyle.Regular, GraphicsUnit.Pixel));
            ReplaceFont(ref unitFont, new Font(DigitFontName, size * 0.34f, FontStyle.Regular, GraphicsUnit.Pixel));
            using (Graphics g = CreateGraphics())
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                StringFormat sf = StringFormat.GenericTypographic;
                digitW = 0;
                for (int d = 0; d <= 9; d++)
                {
                    charW[d] = g.MeasureString(d.ToString(), bigFont, 1000, sf).Width;
                    digitW = Math.Max(digitW, charW[d]);
                }
                unitW = 0;
                foreach (string u in new string[] { "h", "m", "s" })
                    unitW = Math.Max(unitW, g.MeasureString(u, unitFont, 1000, sf).Width);
            }
            digitW *= 1.04f;
            gapS = size * 0.06f;
            gapL = size * 0.22f;
            bigAscent = Ascent(bigFont);
            unitAscent = Ascent(unitFont);
            return 6 * digitW + 3 * (gapS + unitW) + 2 * gapL;
        }

        // メーターと光の描き直し範囲
        RectangleF MeterPaintRect(int i)
        {
            RectangleF m = meterRects[i];
            return RectangleF.Inflate(m, m.Height * 1.4f + 3, m.Height * 1.4f + 3);
        }

        // メーターの先端が a → b に動いたときの描き直し範囲
        RectangleF MeterEdgeRect(int i, float a, float b)
        {
            RectangleF m = meterRects[i];
            float inf = m.Height * 1.4f + 3;
            float lw = Math.Max(1.5f, m.Height * 0.22f);
            return RectangleF.FromLTRB(m.X + Math.Min(a, b) - lw - inf, m.Y - inf, m.X + Math.Max(a, b) + inf, m.Bottom + inf);
        }

        // 数字1文字ぶんの描き直し範囲 (上下に動く分を含む)
        RectangleF DigitCell(int i, int p)
        {
            int k = p / 2, c = p % 2;
            RectangleF dr = digitRects[i];
            float x = dr.X + k * (2 * digitW + gapS + unitW + gapL) + c * digitW;
            float size = bigFont.Size;
            return new RectangleF(x - 3, dr.Y - size * 0.2f, digitW + 6, size * 1.45f);
        }

        // 1行ぶん (パネル・光のはみ出しを含む) の描き直し範囲
        RectangleF RowPaintRect(int i)
        {
            return RectangleF.Union(RectangleF.Inflate(panelRects[i], 4, 4), MeterPaintRect(i));
        }

        static float Ascent(Font f)
        {
            FontFamily ff = f.FontFamily;
            return f.Size * ff.GetCellAscent(f.Style) / ff.GetEmHeight(f.Style);
        }

        static void ReplaceFont(ref Font field, Font f)
        {
            if (field != null) field.Dispose();
            field = f;
        }

        // ---------------------------------------------------------------- 描画
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BgColor);
            if (bigFont == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            double now = clock.Elapsed.TotalSeconds;
            Rectangle clip = e.ClipRectangle;
            for (int i = 0; i < 2; i++)
            {
                if (!clip.IntersectsWith(Rectangle.Ceiling(RowPaintRect(i)))) continue;
                DrawPanel(g, i, now);
                RectangleF labelArea = new RectangleF(rowRects[i].X, rowRects[i].Y, rowRects[i].Width, labelFont.Height * 1.3f);
                if (clip.IntersectsWith(Rectangle.Ceiling(labelArea))) DrawLabel(g, i);
                if (clip.IntersectsWith(Rectangle.Ceiling(fieldRects[i][0])) || clip.IntersectsWith(Rectangle.Ceiling(fieldRects[i][2])) || clip.IntersectsWith(Rectangle.Ceiling(fieldRects[i][1])))
                    DrawDigits(g, i, now, clip);
                DrawMeter(g, i, now);
            }
            if (options.Visible && clip.IntersectsWith(Rectangle.Ceiling(options.PaintRect)))
                options.Draw(g);
            if (clip.Bottom > resetRect.Top)
            {
                DrawResetButton(g);
                DrawHint(g);
                DrawGear(g);
            }
        }

        // 歯車アイコン (開閉に合わせて少し回る)
        void DrawGear(Graphics g)
        {
            RectangleF r = gearRect;
            bool lit = hoverGear || options.IsOpen;
            Color c = lit ? TextBright : TextDim;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            float R = r.Height * 0.32f, Ri = R * 0.74f, hole = R * 0.34f;
            double rot = options.OpenAmount * Math.PI / 4;   // 開閉の進み具合で回す
            const int teeth = 8;
            double step = 2 * Math.PI / teeth;
            PointF[] pts = new PointF[teeth * 4];
            double[] fr = new double[] { 0.20, 0.33, 0.67, 0.80 };
            float[] rr = new float[] { Ri, R, R, Ri };
            for (int k = 0; k < teeth; k++)
                for (int j = 0; j < 4; j++)
                {
                    double a = rot + (k + fr[j]) * step;
                    pts[k * 4 + j] = new PointF(cx + (float)Math.Cos(a) * rr[j], cy + (float)Math.Sin(a) * rr[j]);
                }
            using (GraphicsPath p = new GraphicsPath(FillMode.Alternate))
            {
                p.AddPolygon(pts);
                p.AddEllipse(cx - hole, cy - hole, hole * 2, hole * 2);
                using (Brush b = new SolidBrush(c)) g.FillPath(b, p);
            }
        }

        void DrawPanel(Graphics g, int i, double now)
        {
            float gl = Glow(i, now);
            int a = (int)(18 * blend[i] + 46 * gl);
            using (GraphicsPath p = RoundRect(panelRects[i], panelRects[i].Height * 0.08f))
            {
                using (Brush b = new SolidBrush(Color.FromArgb(6, 255, 255, 255)))
                    g.FillPath(b, p);
                if (a > 0)
                    using (Brush b = new SolidBrush(Color.FromArgb(Math.Min(255, a), Accent[i])))
                        g.FillPath(b, p);
            }
        }

        void DrawLabel(Graphics g, int i)
        {
            RectangleF r = rowRects[i];
            float bl = blend[i];
            bool unused = (i == 1 && !engine.IsInterval);
            string name = "タイマー " + (i + 1);
            string label = unused ? name + "   (0 秒 = 使わない)" : name;
            Color lblColor = Mix(Mix(Accent[i], TextDim, 0.55f), Accent[i], bl);
            using (Brush b = new SolidBrush(lblColor))
                g.DrawString(label, labelFont, b, r.X, r.Y);

            // 動作状態のアイコン (強調の度合いに合わせて現れる)
            if (bl > 0.02f)
            {
                SizeF ls = g.MeasureString(name, labelFont);
                float s = labelFont.Size * 0.75f;
                float ix = r.X + ls.Width + s * 0.6f;
                float iy = r.Y + (ls.Height - s) / 2f;
                using (Brush b = new SolidBrush(Color.FromArgb((int)(255 * bl), Accent[i])))
                {
                    if (engine.Running)
                        g.FillPolygon(b, new PointF[] { new PointF(ix, iy), new PointF(ix + s * 0.85f, iy + s / 2f), new PointF(ix, iy + s) });
                    else
                    {
                        g.FillRectangle(b, ix, iy, s * 0.3f, s);
                        g.FillRectangle(b, ix + s * 0.55f, iy, s * 0.3f, s);
                    }
                }
            }
        }

        void DrawDigits(Graphics g, int i, double now, Rectangle clip)
        {
            float bl = blend[i];
            float gl = Glow(i, now);
            RectangleF dr = digitRects[i];

            // ホイール操作の目印 (停止中にカーソルが乗っている桁)
            if (hoverRow == i && hoverField >= 0 && !engine.Running)
            {
                RectangleF fr = fieldRects[i][hoverField];
                RectangleF hr = new RectangleF(fr.X + gapL * 0.15f, dr.Y - dr.Height * 0.06f, fr.Width - gapL * 0.3f, dr.Height * 1.12f);
                using (GraphicsPath p = RoundRect(hr, dr.Height * 0.12f))
                using (Brush b = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
                    g.FillPath(b, p);
            }

            Color numColor = Mix(TextDim, TextBright, bl);
            numColor = Mix(numColor, Mix(Accent[i], Color.White, 0.55f), gl * 0.6f);
            Color unitColor = Mix(TextFaint, UnitBright, bl);

            float amp = bigFont.Size * 0.16f;
            float baseline = dr.Y + dr.Height * 0.5f + bigFont.Size * 0.36f;
            float x = dr.X;
            string cur = shownDigits[i];
            string[] units = new string[] { "h", "m", "s" };
            StringFormat sf = StringFormat.GenericTypographic;
            using (Brush ub = new SolidBrush(unitColor))
            {
                for (int k = 0; k < 3; k++)
                {
                    for (int c = 0; c < 2; c++)
                    {
                        int p = k * 2 + c;
                        double age = now - digitT[i][p];
                        if (!clip.IntersectsWith(Rectangle.Ceiling(DigitCell(i, p)))) { x += digitW; continue; }
                        if (age >= 0 && age < DigitAnimDur)
                        {
                            float t = (float)(age / DigitAnimDur);
                            float ease = 1f - (1f - t) * (1f - t) * (1f - t);
                            int dir = digitDir[i][p];  // -1: 減った → 上から下へ / +1: 増えた → 下から上へ
                            float yNew = (dir < 0 ? -1 : 1) * (1f - ease) * amp;
                            float yOld = (dir < 0 ? 1 : -1) * ease * amp;
                            DrawDigitChar(g, prevDigits[i][p], x, baseline + yOld, Color.FromArgb((int)(255 * (1f - ease) * (1f - ease)), numColor), sf);
                            DrawDigitChar(g, cur[p], x, baseline + yNew, Color.FromArgb((int)(255 * Math.Min(1f, ease * 1.3f)), numColor), sf);
                        }
                        else
                        {
                            DrawDigitChar(g, cur[p], x, baseline, numColor, sf);
                        }
                        x += digitW;
                    }
                    x += gapS;
                    g.DrawString(units[k], unitFont, ub, x, baseline - unitAscent, sf);
                    x += unitW;
                    if (k < 2) x += gapL;
                }
            }
        }

        void DrawDigitChar(Graphics g, char ch, float x, float baseline, Color c, StringFormat sf)
        {
            if (c.A <= 2) return;
            int d = ch - '0';
            float cw = (d >= 0 && d <= 9) ? charW[d] : digitW;
            using (Brush b = new SolidBrush(c))
                g.DrawString(ch.ToString(), bigFont, b, x + (digitW - cw) / 2f, baseline - bigAscent, sf);
        }

        void DrawMeter(Graphics g, int i, double now)
        {
            RectangleF m = meterRects[i];
            float bl = blend[i];
            float gl = Glow(i, now);
            Color acc = Accent[i];
            float rad = m.Height / 2f;

            // 溝
            using (GraphicsPath track = RoundRect(m, rad))
            using (Brush tb = new SolidBrush(Mix(BgColor, acc, 0.10f + 0.04f * bl)))
                g.FillPath(tb, track);

            float frac = Math.Max(0f, Math.Min(1f, meterDisp[i]));
            float fw = m.Width * frac;
            if (fw < 0.5f) return;
            RectangleF filled = new RectangleF(m.X, m.Y, fw, m.Height);

            // ぼんやりした光 (動いている側はうっすら、切り替え時は強く)
            float glowStrength = 0.22f * bl * (engine.Running ? 1f : 0.5f) + 0.9f * gl;
            if (glowStrength > 0.01f)
            {
                for (int j = 3; j >= 1; j--)
                {
                    float inf = m.Height * 0.38f * j;
                    RectangleF gr = RectangleF.Inflate(filled, inf, inf);
                    int a = (int)(glowStrength * 46f / j);
                    if (a <= 0) continue;
                    using (GraphicsPath gp = RoundRect(gr, rad + inf))
                    using (Brush gb = new SolidBrush(Color.FromArgb(Math.Min(255, a), acc)))
                        g.FillPath(gb, gp);
                }
            }

            // 本体 (溝の形で切り抜いて、なめらかな端にする)
            Color main = Mix(Mix(acc, TextDim, 0.62f), acc, bl);
            Color top = Mix(main, Color.White, 0.22f + 0.3f * gl);
            GraphicsState st = g.Save();
            using (GraphicsPath track = RoundRect(m, rad))
            {
                g.SetClip(track, CombineMode.Intersect);
                RectangleF br = new RectangleF(m.X, m.Y - 1, m.Width, m.Height + 2);
                using (LinearGradientBrush lb = new LinearGradientBrush(br, top, main, LinearGradientMode.Vertical))
                    g.FillRectangle(lb, filled);

                // 先端の明るい線 (動作中のみ)
                if (engine.Running && engine.Active == i && frac < 0.999f)
                {
                    float lw = Math.Max(1.5f, m.Height * 0.22f);
                    using (Brush eb = new SolidBrush(Color.FromArgb((int)(170 * bl), 255, 255, 255)))
                        g.FillRectangle(eb, m.X + fw - lw, m.Y, lw, m.Height);
                }
            }
            g.Restore(st);
        }

        void DrawResetButton(Graphics g)
        {
            RectangleF r = resetRect;
            Color c = hoverReset ? TextBright : TextDim;
            float s = r.Height * 0.42f;
            float cx = r.X + r.Height * 0.5f, cy = r.Y + r.Height * 0.5f;
            using (Pen p = new Pen(c, Math.Max(1.5f, s * 0.13f)))
            {
                g.DrawArc(p, cx - s / 2f, cy - s / 2f, s, s, -60, 300);
                // 矢じり
                double a = -60 * Math.PI / 180.0;
                float ax = cx + (float)Math.Cos(a) * s / 2f, ay = cy + (float)Math.Sin(a) * s / 2f;
                float h = s * 0.35f;
                g.DrawLine(p, ax, ay, ax - h, ay - h * 0.15f);
                g.DrawLine(p, ax, ay, ax + h * 0.1f, ay - h);
            }
            using (Brush b = new SolidBrush(c))
            {
                SizeF ts = g.MeasureString("リセット", hintFont);
                g.DrawString("リセット", hintFont, b, r.X + r.Height * 0.95f, cy - ts.Height / 2f);
            }
        }

        void DrawHint(Graphics g)
        {
            string hint = "クリック / Space で再生・一時停止　｜　数字の上でホイール：h・m は ±1、s は ±10";
            using (Brush b = new SolidBrush(HintColor))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Far;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(hint, hintFont, b, hintRect, sf);
            }
        }

        static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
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
        // 数字のまわりなら行番号を返し、field にどの桁 (0=h,1=m,2=s) かを入れる
        int FieldHit(Point pt, out int field)
        {
            field = -1;
            if (options.Contains(pt)) return -1;   // オプション欄に隠れている
            for (int i = 0; i < 2; i++)
                for (int k = 0; k < 3; k++)
                    if (fieldRects[i][k].Contains(pt)) { field = k; return i; }
            field = -1;
            return -1;
        }

        bool downInPanel;   // オプション欄の中で押したか (クリックで再生を切り替えない)

        // 歯車のまわり (クリックしても再生・一時停止にしない範囲)
        RectangleF GearZone
        {
            get { return RectangleF.Inflate(gearRect, gearRect.Height * 0.35f, gearRect.Height * 0.25f); }
        }

        void InvalidatePanel()
        {
            Invalidate(Rectangle.Ceiling(options.PaintRect));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            downInPanel = options.Contains(e.Location);
            if (e.Button == MouseButtons.Left && downInPanel && options.MouseDown(e.Location))
                InvalidatePanel();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if ((downInPanel || options.Dragging) && options.MouseUp(e.Location))
                InvalidatePanel();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point pt = e.Location;

            if (options.Dragging || options.Contains(pt))
            {
                if (options.MouseMove(pt)) InvalidatePanel();
                if (hoverRow != -1 || hoverReset || hoverGear) { hoverRow = -1; hoverField = -1; hoverReset = false; hoverGear = false; Invalidate(); }
                Cursor = options.Dragging || options.IsOverControl(pt) ? Cursors.Hand : Cursors.Default;
                return;
            }
            options.MouseLeave();

            int hf;
            int hd = FieldHit(pt, out hf);
            bool hr = resetRect.Contains(pt);
            bool hg = gearRect.Contains(pt);
            if (hd != hoverRow || hf != hoverField || hr != hoverReset || hg != hoverGear)
            {
                hoverRow = hd;
                hoverField = hf;
                hoverReset = hr;
                hoverGear = hg;
                wheelAccum = 0;
                Invalidate();
            }
            Cursor = (hr || hg) ? Cursors.Hand : (hd >= 0 && !engine.Running ? Cursors.SizeNS : Cursors.Default);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            options.MouseLeave();
            if (hoverRow != -1 || hoverReset || hoverGear) { hoverRow = -1; hoverField = -1; hoverReset = false; hoverGear = false; }
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            Point pt = e.Location;
            if (downInPanel || options.Contains(pt)) return;          // オプション欄の中
            if (gearRect.Contains(pt)) { ToggleOptions(); return; }
            if (GearZone.Contains(pt)) return;                         // 歯車のまわり
            if (resetRect.Contains(pt)) { ResetTimer(); return; }
            int f;
            if (FieldHit(pt, out f) >= 0) return;                     // 数字のまわりは反応しない
            TogglePlay();
        }

        void ToggleOptions()
        {
            options.Toggle();
            if (!options.IsOpen) SaveSettings();   // 閉じたときに保存
            Kick();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            wheelAccum += e.Delta;
            int steps = wheelAccum / 120;
            if (steps == 0) return;
            wheelAccum -= steps * 120;

            if (options.Contains(e.Location))
            {
                if (options.Wheel(e.Location, steps)) InvalidatePanel();
                return;
            }
            int f;
            int i = FieldHit(e.Location, out f);
            if (i < 0 || engine.Running) { wheelAccum = 0; return; }
            engine.AdjustField(i, f, steps);
            Kick();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Space) { TogglePlay(); return true; }
            if (keyData == Keys.Escape && options.IsOpen) { ToggleOptions(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------------------------------------------------------------- ウィンドウ
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1;
                DwmSetWindowAttribute(Handle, 20, ref on, 4);  // 暗いタイトルバー
            }
            catch { }
        }

        // 前回のウィンドウ位置と大きさを戻す (画面外になる場合は中央のまま)
        void RestoreWindowBounds()
        {
            int w = settings.GetInt("window.w", 0), h = settings.GetInt("window.h", 0);
            if (w < MinimumSize.Width || h < MinimumSize.Height) return;
            Rectangle r = new Rectangle(settings.GetInt("window.x", 0), settings.GetInt("window.y", 0), w, h);
            foreach (Screen s in Screen.AllScreens)
            {
                Rectangle vis = Rectangle.Intersect(s.WorkingArea, r);
                if (vis.Width >= 100 && vis.Height >= 60)
                {
                    StartPosition = FormStartPosition.Manual;
                    Bounds = r;
                    if (settings.GetBool("window.maximized", false)) WindowState = FormWindowState.Maximized;
                    return;
                }
            }
        }

        void SaveSettings()
        {
            settings.Set("timer1", engine.GetDuration(0));
            settings.Set("timer2", engine.GetDuration(1));
            Rectangle b = (WindowState == FormWindowState.Normal) ? Bounds : RestoreBounds;
            settings.Set("window.x", b.X);
            settings.Set("window.y", b.Y);
            settings.Set("window.w", b.Width);
            settings.Set("window.h", b.Height);
            settings.Set("window.maximized", WindowState == FormWindowState.Maximized);
            for (int i = 0; i < 2; i++)
            {
                string p = "alarm" + (i + 1) + ".";
                settings.Set(p + "sound", soundIds[i]);
                settings.Set(p + "useFile", useFiles[i]);
                settings.Set(p + "file", alarmFiles[i]);
            }
            settings.Set("alarm.volume", alarm.Volume);
            settings.Set("alarm.count", alarmCount);
            settings.Set("alarm.maxSec", alarmMaxSec);
            settings.Set("mini.on", miniOn);
            settings.Set("mini.pos", miniPos);
            settings.Set("mini.width", miniWidth);
            settings.Set("mini.thick", miniThick);
            settings.Set("mini.opacity", miniOpacity);
            settings.Save();
        }

        void LoadMiniSettings()
        {
            miniOn = settings.GetBool("mini.on", false);
            miniPos = Math.Max(0, Math.Min(5, settings.GetInt("mini.pos", 4)));
            miniWidth = settings.GetInt("mini.width", 25);
            if (Array.IndexOf(MiniWidthChoices, miniWidth) < 0) miniWidth = 25;
            miniThick = settings.GetInt("mini.thick", 4);
            if (Array.IndexOf(MiniThickChoices, miniThick) < 0) miniThick = 4;
            miniOpacity = Math.Max(0.1, Math.Min(1.0, settings.GetDouble("mini.opacity", 0.7)));
        }

        // ---------------------------------------------------------------- ミニメーター
        void ApplyMini()
        {
            if (!miniOn)
            {
                if (mini != null && mini.Visible) mini.Hide();
                return;
            }
            if (mini == null) mini = new MiniMeterForm(Accent);
            if (WindowState != FormWindowState.Minimized || miniScreen == null)
                miniScreen = Screen.FromControl(this);
            mini.ApplyLayout(miniScreen, miniPos, miniWidth, (int)Math.Round(miniThick * dpi), miniOpacity, !engine.IsInterval);
            if (!mini.Visible) mini.Show();
            UpdateMini();
        }

        void UpdateMini()
        {
            if (mini == null || !mini.Visible) return;
            double f1 = engine.GetDuration(0) > 0 ? engine.Fraction(0) : 0;
            double f2 = engine.GetDuration(1) > 0 ? engine.Fraction(1) : 0;
            bool single = !engine.IsInterval;
            mini.UpdateMeters(f1, f2, engine.Active, single);

            double now = clock.Elapsed.TotalSeconds;
            if (now - lastTopmostT > 2.0)
            {
                lastTopmostT = now;
                mini.ReassertTopMost();
            }
        }

        // タイマー2 を 0 にした / 戻したときは、ミニメーターの本数を変える
        bool lastMiniSingle;
        void CheckMiniBars()
        {
            bool single = !engine.IsInterval;
            if (single != lastMiniSingle)
            {
                lastMiniSingle = single;
                if (miniOn) ApplyMini();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            lastMiniSingle = !engine.IsInterval;
            ApplyMini();
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            // メインウィンドウを別の画面へ動かしたら、ミニメーターもその画面へ
            if (miniOn && mini != null && WindowState != FormWindowState.Minimized)
            {
                Screen s = Screen.FromControl(this);
                if (miniScreen == null || !s.Equals(miniScreen)) ApplyMini();
            }
        }

        void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            miniScreen = null;
            if (miniOn) ApplyMini();
        }

        void LoadAlarmSettings()
        {
            for (int i = 0; i < 2; i++)
            {
                string p = "alarm" + (i + 1) + ".";
                // タイマー1 は、音が1つだけだった頃の設定 (alarm.sound など) も引き継ぐ
                string defSound = i == 0 ? settings.GetString("alarm.sound", "chime") : "marimba";
                string defFile = i == 0 ? settings.GetString("alarm.file", "") : "";
                bool defUse = i == 0 && settings.GetBool("alarm.useFile", false);
                soundIds[i] = settings.GetString(p + "sound", defSound);
                if (Array.IndexOf(SoundSynth.Ids, soundIds[i]) < 0) soundIds[i] = SoundSynth.Ids[0];
                alarmFiles[i] = settings.GetString(p + "file", defFile);
                useFiles[i] = settings.GetBool(p + "useFile", defUse) && alarmFiles[i].Length > 0;
            }
            settings.Remove("alarm.sound");
            settings.Remove("alarm.file");
            settings.Remove("alarm.useFile");
            alarm.Volume = settings.GetDouble("alarm.volume", 0.7);
            alarmCount = settings.GetInt("alarm.count", 2);
            if (Array.IndexOf(CountChoices, alarmCount) < 0) alarmCount = 2;
            alarmMaxSec = settings.GetInt("alarm.maxSec", 0);
            if (Array.IndexOf(MaxSecChoices, alarmMaxSec) < 0) alarmMaxSec = 0;
        }

        // タイマー i が終わったときに鳴らす音のファイル
        string CurrentSoundPath(int i)
        {
            if (useFiles[i] && alarmFiles[i].Length > 0 && System.IO.File.Exists(alarmFiles[i])) return alarmFiles[i];
            return SoundSynth.GetPath(soundIds[i]);
        }

        // "sound2" → 1 のように、キーの末尾の番号からタイマーを決める
        static int KeyIndex(string key)
        {
            return key.EndsWith("2") ? 1 : 0;
        }

        void OnAlarmStateChanged(object sender, EventArgs e)
        {
            if (!alarm.IsPlaying) previewing = false;
            if (options.Visible) InvalidatePanel();
        }

        void StartPreview(int i, int count)
        {
            previewing = true;
            previewIndex = i;
            alarm.Play(CurrentSoundPath(i), count, alarmMaxSec);
        }

        // ---------------------------------------------------------------- オプション欄とのやりとり
        // 音の選択肢: 内蔵の音 + (ファイルを選んでいれば) ファイル
        int SoundChoiceCount(int i) { return SoundSynth.Ids.Length + (alarmFiles[i].Length > 0 ? 1 : 0); }

        int GetSoundChoice(int i)
        {
            return useFiles[i] && alarmFiles[i].Length > 0 ? SoundSynth.Ids.Length : Math.Max(0, Array.IndexOf(SoundSynth.Ids, soundIds[i]));
        }

        void SetSoundChoice(int i, int value)
        {
            if (value >= SoundSynth.Ids.Length) useFiles[i] = true;
            else { useFiles[i] = false; soundIds[i] = SoundSynth.Ids[value]; }
        }

        public string GetText(string key)
        {
            switch (key)
            {
                case "sound1":
                case "sound2":
                    {
                        int i = KeyIndex(key);
                        return useFiles[i] && alarmFiles[i].Length > 0 ? "ファイル" : SoundSynth.NameOf(soundIds[i]);
                    }
                case "preview1":
                case "preview2":
                    return (previewing && alarm.IsPlaying && previewIndex == KeyIndex(key)) ? "停止" : "試聴";
                case "file1":
                case "file2":
                    {
                        string f = alarmFiles[KeyIndex(key)];
                        return f.Length > 0 ? System.IO.Path.GetFileName(f) : "選ぶ…";
                    }
                case "volume": return ((int)Math.Round(alarm.Volume * 100)).ToString() + "%";
                case "count": return alarmCount.ToString() + " 回";
                case "maxlen": return alarmMaxSec == 0 ? "最後まで" : alarmMaxSec.ToString() + " 秒まで";
                case "mini.on": return miniOn ? "表示する" : "表示しない";
                case "mini.pos": return MiniPosNames[miniPos];
                case "mini.width": return "画面の " + miniWidth.ToString() + "%";
                case "mini.thick": return miniThick.ToString() + " px";
                case "mini.opacity": return ((int)Math.Round(miniOpacity * 100)).ToString() + "%";
            }
            return "";
        }

        public void Cycle(string key, int dir)
        {
            switch (key)
            {
                case "sound1":
                case "sound2":
                    {
                        int i = KeyIndex(key);
                        int n = SoundChoiceCount(i);
                        SetSoundChoice(i, ((GetSoundChoice(i) + dir) % n + n) % n);
                        StartPreview(i, 1);   // 選んだ音をすぐ聞かせる
                        break;
                    }
                case "count":
                    alarmCount = StepChoice(CountChoices, alarmCount, dir);
                    break;
                case "maxlen":
                    alarmMaxSec = StepChoice(MaxSecChoices, alarmMaxSec, dir);
                    break;
                case "mini.pos":
                    miniPos = ((miniPos + dir) % 6 + 6) % 6;
                    ApplyMini();
                    break;
                case "mini.width":
                    miniWidth = StepChoice(MiniWidthChoices, miniWidth, dir);
                    ApplyMini();
                    break;
                case "mini.thick":
                    miniThick = StepChoice(MiniThickChoices, miniThick, dir);
                    ApplyMini();
                    break;
            }
        }

        static int StepChoice(int[] choices, int cur, int dir)
        {
            int i = Array.IndexOf(choices, cur);
            if (i < 0) i = 0;
            i = Math.Max(0, Math.Min(choices.Length - 1, i + dir));
            return choices[i];
        }

        public float GetSlider(string key)
        {
            if (key == "volume") return (float)alarm.Volume;
            if (key == "mini.opacity") return (float)miniOpacity;
            return 0f;
        }

        public void SetSlider(string key, float v, bool final)
        {
            if (key == "volume")
            {
                alarm.Volume = v;
                if (final && !alarm.IsPlaying) StartPreview(previewIndex, 1);   // 離したときに今の音量で鳴らす
            }
            else if (key == "mini.opacity")
            {
                miniOpacity = Math.Max(0.1, v);
                ApplyMini();
            }
        }

        public void Press(string key)
        {
            switch (key)
            {
                case "preview1":
                case "preview2":
                    {
                        int i = KeyIndex(key);
                        if (previewing && alarm.IsPlaying && previewIndex == i) alarm.Stop();
                        else StartPreview(i, alarmCount);
                        break;
                    }
                case "file1":
                case "file2":
                    ChooseFile(KeyIndex(key));
                    break;
            }
        }

        public bool GetToggle(string key) { return key == "mini.on" && miniOn; }

        public void SetToggle(string key, bool v)
        {
            if (key == "mini.on")
            {
                miniOn = v;
                ApplyMini();
            }
        }

        void ChooseFile(int i)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "タイマー" + (i + 1) + " のアラームに使う音声ファイル";
                dlg.Filter = "音声ファイル (*.wav;*.mp3;*.wma;*.m4a;*.aac)|*.wav;*.mp3;*.wma;*.m4a;*.aac|すべてのファイル (*.*)|*.*";
                string start = alarmFiles[i].Length > 0 ? alarmFiles[i] : alarmFiles[1 - i];
                if (start.Length > 0)
                {
                    try { dlg.InitialDirectory = System.IO.Path.GetDirectoryName(start); } catch { }
                }
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    alarmFiles[i] = dlg.FileName;
                    useFiles[i] = true;
                    StartPreview(i, 1);
                }
            }
            InvalidatePanel();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveSettings();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                frameTimer.Dispose();
                alarm.Dispose();
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                if (mini != null) mini.Dispose();
                if (bigFont != null) bigFont.Dispose();
                if (unitFont != null) unitFont.Dispose();
                if (labelFont != null) labelFont.Dispose();
                if (hintFont != null) hintFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
