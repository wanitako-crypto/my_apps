using System;
using System.Collections.Generic;
using System.IO;

namespace IntervalTimer
{
    // 内蔵のアラーム音をコードで合成し、一時フォルダに WAV として書き出す
    public static class SoundSynth
    {
        public static readonly string[] Ids = new string[] { "chime", "bell", "beep", "marimba", "soft" };
        public static readonly string[] Names = new string[] { "チャイム", "ベル", "ピピピ", "マリンバ", "やさしい" };

        const int SR = 44100;
        static readonly Dictionary<string, string> made = new Dictionary<string, string>();

        public static string NameOf(string id)
        {
            int i = Array.IndexOf(Ids, id);
            return i >= 0 ? Names[i] : Names[0];
        }

        public static string GetPath(string id)
        {
            if (Array.IndexOf(Ids, id) < 0) id = Ids[0];
            string p;
            if (made.TryGetValue(id, out p)) return p;

            string dir = Path.Combine(Path.GetTempPath(), "IntervalTimer");
            p = Path.Combine(dir, id + ".wav");
            try
            {
                Directory.CreateDirectory(dir);
                WriteWav(p, Generate(id));
            }
            catch
            {
                // 別の起動中のタイマーが使用中などで書けないときは、既にあるファイルをそのまま使う
            }
            made[id] = p;
            return p;
        }

        static float[] Generate(string id)
        {
            switch (id)
            {
                case "bell": return Bell();
                case "beep": return Beep();
                case "marimba": return Marimba();
                case "soft": return Soft();
                default: return Chime();
            }
        }

        // 2音のチャイム (ミ → ド)
        static float[] Chime()
        {
            float[] b = new float[(int)(SR * 1.9)];
            double[] notes = { 1318.51, 1046.50 };
            for (int k = 0; k < 2; k++)
            {
                double st = k * 0.38, f = notes[k];
                AddTone(b, st, f, 1.0, 3.0, 0.004);
                AddTone(b, st, f * 2, 0.28, 5.0, 0.004);
                AddTone(b, st, f * 3, 0.10, 7.0, 0.003);
                AddTone(b, st, f * 4.17, 0.05, 9.0, 0.002);
            }
            return Normalize(b);
        }

        // 鐘のような1打
        static float[] Bell()
        {
            float[] b = new float[(int)(SR * 2.6)];
            double f = 784.0;
            double[][] parts = {
                new double[] { 0.5, 0.35, 1.2 }, new double[] { 1.0, 1.0, 1.6 }, new double[] { 1.2, 0.45, 2.2 },
                new double[] { 1.5, 0.30, 2.6 }, new double[] { 2.0, 0.40, 3.0 }, new double[] { 2.5, 0.15, 4.0 },
                new double[] { 3.0, 0.12, 5.0 }, new double[] { 4.08, 0.06, 7.0 }
            };
            foreach (double[] p in parts) AddTone(b, 0, f * p[0], p[1], p[2], 0.002);
            return Normalize(b);
        }

        // デジタル時計風の「ピピピ」
        static float[] Beep()
        {
            float[] b = new float[(int)(SR * 1.0)];
            for (int k = 0; k < 3; k++)
            {
                AddBeep(b, k * 0.14, 0.08, 2093.0, 1.0);
                AddBeep(b, k * 0.14, 0.08, 2093.0 * 3, 0.15);
            }
            return Normalize(b);
        }

        // マリンバの上り分散和音 (ド ミ ソ ド)
        static float[] Marimba()
        {
            float[] b = new float[(int)(SR * 1.5)];
            double[] notes = { 523.25, 659.25, 783.99, 1046.50 };
            for (int k = 0; k < 4; k++)
            {
                double st = k * 0.11, f = notes[k];
                double dec = (k == 3) ? 3.5 : 5.5;
                AddTone(b, st, f, 1.0, dec, 0.002);
                AddTone(b, st, f * 3.93, 0.25, 14.0, 0.001);
                AddTone(b, st, f * 9.2, 0.06, 25.0, 0.001);
            }
            return Normalize(b);
        }

        // やわらかい2音 (ゆっくり立ち上がる)
        static float[] Soft()
        {
            float[] b = new float[(int)(SR * 2.0)];
            double[] notes = { 659.25, 880.0 };
            for (int k = 0; k < 2; k++)
            {
                double st = k * 0.45, f = notes[k];
                AddTone(b, st, f, 1.0, 2.2, 0.06);
                AddTone(b, st, f * 2, 0.12, 3.5, 0.06);
                AddTone(b, st, f * 0.5, 0.18, 2.0, 0.08);
            }
            return Normalize(b);
        }

        static void AddTone(float[] buf, double start, double freq, double amp, double decay, double attack)
        {
            int s0 = (int)(start * SR);
            double w = 2 * Math.PI * freq / SR;
            for (int n = s0; n < buf.Length; n++)
            {
                double t = (n - s0) / (double)SR;
                double env = (t < attack ? t / attack : 1.0) * Math.Exp(-t * decay);
                if (t > attack && env < 1e-4) break;
                buf[n] += (float)(amp * env * Math.Sin(w * (n - s0)));
            }
        }

        static void AddBeep(float[] buf, double start, double dur, double freq, double amp)
        {
            int s0 = (int)(start * SR), len = (int)(dur * SR);
            int fade = (int)(0.004 * SR);
            double w = 2 * Math.PI * freq / SR;
            for (int j = 0; j < len && s0 + j < buf.Length; j++)
            {
                double env = 1.0;
                if (j < fade) env = j / (double)fade;
                else if (j > len - fade) env = (len - j) / (double)fade;
                buf[s0 + j] += (float)(amp * env * Math.Sin(w * j));
            }
        }

        static float[] Normalize(float[] b)
        {
            float peak = 0;
            foreach (float v in b) peak = Math.Max(peak, Math.Abs(v));
            if (peak > 0)
            {
                float k = 0.85f / peak;
                for (int i = 0; i < b.Length; i++) b[i] *= k;
            }
            return b;
        }

        static void WriteWav(string path, float[] samples)
        {
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                int dataLen = samples.Length * 2;
                w.Write(new char[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + dataLen);
                w.Write(new char[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
                w.Write(16);
                w.Write((short)1);      // PCM
                w.Write((short)1);      // mono
                w.Write(SR);
                w.Write(SR * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(new char[] { 'd', 'a', 't', 'a' });
                w.Write(dataLen);
                foreach (float v in samples)
                {
                    int s = (int)Math.Round(v * 32767.0);
                    if (s > 32767) s = 32767; else if (s < -32768) s = -32768;
                    w.Write((short)s);
                }
            }
        }
    }
}
