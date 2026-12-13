using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace IntervalTimer
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        static string LogPath
        {
            get { return Path.Combine(Application.StartupPath, "IntervalTimer.error.log"); }
        }

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }

            // 思わぬエラーで落ちないように、記録だけして動き続ける
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e) { WriteLog(e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { WriteLog(e.ExceptionObject as Exception); };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        static void WriteLog(Exception ex)
        {
            try
            {
                string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" +
                              (ex != null ? ex.ToString() : "(不明なエラー)") + "\r\n\r\n";
                File.AppendAllText(LogPath, text, Encoding.UTF8);
            }
            catch { }
        }
    }
}
