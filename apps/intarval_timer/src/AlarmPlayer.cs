using System;
using System.IO;
using System.Windows.Media;

namespace IntervalTimer
{
    // アラームの再生。音量を変えられるよう WPF の MediaPlayer を使う。
    // 指定回数くり返し、最長時間を過ぎたら止める。
    public class AlarmPlayer : IDisposable
    {
        MediaPlayer mp;
        readonly System.Windows.Forms.Timer capTimer = new System.Windows.Forms.Timer();
        double volume = 0.7;   // 0〜1 (スライダーの値)
        int remaining;
        double maxSec;
        string currentPath;
        bool playing;
        bool usedFallback;
        System.Media.SoundPlayer legacy;  // MediaPlayer が使えない環境向け (音量は変えられない)

        public event EventHandler StateChanged;

        public AlarmPlayer()
        {
            capTimer.Tick += delegate { Stop(); };
        }

        public bool IsPlaying { get { return playing; } }

        public double Volume
        {
            get { return volume; }
            set
            {
                volume = Math.Max(0.0, Math.Min(1.0, value));
                if (mp != null) mp.Volume = Curve(volume);
            }
        }

        // スライダーの値を耳の感じ方に近づける
        static double Curve(double v) { return v * v; }

        // path の音を count 回鳴らす。maxSeconds > 0 ならその時間で打ち切る。
        public void Play(string path, int count, double maxSeconds)
        {
            Stop();
            remaining = Math.Max(1, count);
            maxSec = maxSeconds;
            usedFallback = false;
            Start(path);
            if (maxSec > 0)
            {
                capTimer.Interval = Math.Max(100, (int)(maxSec * 1000));
                capTimer.Start();
            }
        }

        void Start(string path)
        {
            currentPath = path;
            playing = true;
            try
            {
                if (path == null || !File.Exists(path)) throw new FileNotFoundException();
                if (mp == null)
                {
                    mp = new MediaPlayer();
                    mp.MediaEnded += OnEnded;
                    mp.MediaFailed += OnFailed;
                }
                mp.Open(new Uri(path));
                mp.Volume = Curve(volume);
                mp.Play();
            }
            catch
            {
                Fallback();
            }
            Raise();
        }

        void OnEnded(object sender, EventArgs e)
        {
            remaining--;
            if (remaining > 0 && playing)
            {
                mp.Position = TimeSpan.Zero;
                mp.Play();
            }
            else Stop();
        }

        void OnFailed(object sender, ExceptionEventArgs e)
        {
            Fallback();
        }

        // 選んだファイルが鳴らせないときは内蔵のチャイムに切り替える
        void Fallback()
        {
            string chime = SoundSynth.GetPath("chime");
            if (!usedFallback && currentPath != chime)
            {
                usedFallback = true;
                if (mp != null) { try { mp.Close(); } catch { } }
                Start(chime);
                return;
            }
            // MediaPlayer 自体が使えない環境: 音量なしで1回だけ鳴らす
            try
            {
                if (legacy != null) legacy.Dispose();
                legacy = new System.Media.SoundPlayer(chime);
                legacy.Play();
            }
            catch { }
            playing = false;
            capTimer.Stop();
            Raise();
        }

        public void Stop()
        {
            capTimer.Stop();
            bool was = playing;
            playing = false;
            if (mp != null)
            {
                try { mp.Stop(); mp.Close(); } catch { }
            }
            if (legacy != null) { try { legacy.Stop(); } catch { } }
            if (was) Raise();
        }

        void Raise()
        {
            EventHandler h = StateChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            Stop();
            capTimer.Dispose();
            if (legacy != null) legacy.Dispose();
        }
    }
}
