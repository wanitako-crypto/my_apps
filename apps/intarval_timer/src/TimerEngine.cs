using System;
using System.Diagnostics;

namespace IntervalTimer
{
    // 1区間が終わったときの通知内容
    public class PhaseEventArgs : EventArgs
    {
        public int FinishedIndex;  // 終わったタイマー (0 / 1)
        public bool Stopped;       // true = 通常タイマーとして終了し停止した
        public PhaseEventArgs(int finished, bool stopped)
        {
            FinishedIndex = finished;
            Stopped = stopped;
        }
    }

    // タイマー本体。残り時間は「区間開始時の残り − 経過時間 (Stopwatch)」で毎回計算する。
    public class TimerEngine
    {
        public const int MaxSeconds = 99 * 3600 + 59 * 60 + 50; // 99h59m50s

        readonly int[] durations = new int[2];
        int active;
        bool running;
        readonly Stopwatch sw = new Stopwatch();
        double segStartRemainingMs;  // 動作中: 計測を始めた時点の残り
        double pausedRemainingMs;    // 停止中: 保持している残り

        public event EventHandler<PhaseEventArgs> PhaseFinished;

        public TimerEngine(int sec1, int sec2)
        {
            durations[0] = Clamp(sec1, 0, MaxSeconds);
            durations[1] = Clamp(sec2, 0, MaxSeconds);
            Reset();
        }

        public bool Running { get { return running; } }
        public int Active { get { return active; } }
        public bool IsInterval { get { return durations[1] > 0; } }
        public int GetDuration(int i) { return durations[i]; }

        // 区間を始めてから一度も進めていないか (表示の「満タン」判定用)
        public bool IsFresh
        {
            get { return !running && pausedRemainingMs >= durations[active] * 1000.0; }
        }

        double RawRemainingMs
        {
            get { return running ? segStartRemainingMs - sw.Elapsed.TotalMilliseconds : pausedRemainingMs; }
        }

        public double RemainingMs
        {
            get { return Math.Max(0.0, RawRemainingMs); }
        }

        // 表示用の残り秒 (切り上げ: 開始直後は 25:00 のまま、最後に 0 になる)
        public int RemainingSecondsCeil
        {
            get { return (int)Math.Ceiling(RemainingMs / 1000.0 - 1e-6); }
        }

        // 0〜1 の残り割合 (メーター用)
        public double Fraction(int i)
        {
            if (i != active) return 1.0;
            double d = durations[i] * 1000.0;
            if (d <= 0) return 0.0;
            return Math.Max(0.0, Math.Min(1.0, RemainingMs / d));
        }

        public void Toggle()
        {
            if (running) Pause(); else Start();
        }

        public bool Start()
        {
            if (running) return true;
            if (durations[0] <= 0 && durations[1] <= 0) return false;
            if (!IsInterval) active = 0;
            if (pausedRemainingMs <= 0)
            {
                if (durations[active] <= 0) active = 1 - active;
                pausedRemainingMs = durations[active] * 1000.0;
            }
            segStartRemainingMs = pausedRemainingMs;
            sw.Reset();
            sw.Start();
            running = true;
            return true;
        }

        public void Pause()
        {
            if (!running) return;
            pausedRemainingMs = RemainingMs;
            sw.Stop();
            running = false;
        }

        public void Reset()
        {
            running = false;
            sw.Reset();
            active = 0;
            pausedRemainingMs = durations[0] * 1000.0;
        }

        // ホイールでの増減 (停止中のみ呼ぶ想定)
        public void Adjust(int i, int deltaSec)
        {
            int old = durations[i];
            int nv = Clamp(old + deltaSec, 0, MaxSeconds);
            if (nv == old) return;
            durations[i] = nv;
            if (i == active && !running)
            {
                pausedRemainingMs = Math.Max(0.0, Math.Min(nv * 1000.0, pausedRemainingMs + (nv - old) * 1000.0));
            }
            if (!IsInterval && active == 1)
            {
                // タイマー2を0にした → タイマー1だけの通常タイマーへ戻す
                active = 0;
                pausedRemainingMs = durations[0] * 1000.0;
            }
        }

        // 桁ごとの増減。field: 0=時 (±1h), 1=分 (±1m), 2=秒 (±10s)。
        // 各桁は 0〜99 / 0〜59 / 0〜50 の範囲で止まり、ほかの桁へ繰り上がらない。
        // 動いている側を一時停止中に変えたときは、表示中の残り時間の桁を基準にする。
        public void AdjustField(int i, int field, int steps)
        {
            int baseSec = (i == active) ? RemainingSecondsCeil : durations[i];
            int h = baseSec / 3600, m = (baseSec / 60) % 60, s = baseSec % 60;
            if (field == 0) h = Clamp(h + steps, 0, 99);
            else if (field == 1) m = Clamp(m + steps, 0, 59);
            else s = Clamp(s + steps * 10, 0, Math.Max(50, s));  // 一時停止中の 54 秒などは上げずにそのまま
            int target = Clamp(h * 3600 + m * 60 + s, 0, MaxSeconds);
            int delta = target - baseSec;
            if (delta != 0) Adjust(i, delta);
        }

        public void SetDurations(int sec1, int sec2)
        {
            durations[0] = Clamp(sec1, 0, MaxSeconds);
            durations[1] = Clamp(sec2, 0, MaxSeconds);
            Reset();
        }

        // 定期的に呼ぶ。区間の終わりを検出して次へ進める。
        public void Tick()
        {
            if (!running) return;
            double raw = RawRemainingMs;
            if (raw > 0) return;

            int finished = active;
            if (!IsInterval)
            {
                running = false;
                sw.Reset();
                active = 0;
                pausedRemainingMs = durations[0] * 1000.0;
                Fire(finished, true);
                return;
            }

            int next = 1 - active;
            if (durations[next] <= 0) next = active;
            active = next;
            // 検出の遅れ分を次の区間に持ち越して周期をずらさない (スリープ明けなどの大きな遅れは捨てる)
            double carry = Math.Max(-1000.0, raw);
            segStartRemainingMs = durations[next] * 1000.0 + carry;
            sw.Reset();
            sw.Start();
            Fire(finished, false);
        }

        void Fire(int finished, bool stopped)
        {
            EventHandler<PhaseEventArgs> h = PhaseFinished;
            if (h != null) h(this, new PhaseEventArgs(finished, stopped));
        }

        static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }
}
