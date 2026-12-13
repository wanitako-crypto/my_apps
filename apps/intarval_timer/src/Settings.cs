using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace IntervalTimer
{
    // exe と同じフォルダの key=value 形式のテキストファイルに設定を保存する
    public class Settings
    {
        readonly Dictionary<string, string> values = new Dictionary<string, string>();

        public static string FilePath
        {
            get { return Path.Combine(Application.StartupPath, "IntervalTimer.settings.txt"); }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        string t = line.Trim();
                        if (t.Length == 0 || t.StartsWith("#")) continue;
                        int eq = t.IndexOf('=');
                        if (eq <= 0) continue;
                        s.values[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# IntervalTimer settings");
                List<string> keys = new List<string>(values.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (string k in keys) sb.AppendLine(k + "=" + values[k]);
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public string GetString(string key, string def)
        {
            string v;
            return values.TryGetValue(key, out v) ? v : def;
        }

        public int GetInt(string key, int def)
        {
            string v;
            int r;
            if (values.TryGetValue(key, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r)) return r;
            return def;
        }

        public double GetDouble(string key, double def)
        {
            string v;
            double r;
            if (values.TryGetValue(key, out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out r)) return r;
            return def;
        }

        public bool GetBool(string key, bool def)
        {
            string v;
            if (!values.TryGetValue(key, out v)) return def;
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public void Remove(string key) { values.Remove(key); }
        public void Set(string key, string v) { values[key] = v; }
        public void Set(string key, int v) { values[key] = v.ToString(CultureInfo.InvariantCulture); }
        public void Set(string key, double v) { values[key] = v.ToString("0.###", CultureInfo.InvariantCulture); }
        public void Set(string key, bool v) { values[key] = v ? "1" : "0"; }
    }
}
