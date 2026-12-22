using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace ZombiesX.Launcher
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnUnhandled;
            base.OnStartup(e);
        }

        static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Write("unhandled: " + e.Exception);
            MessageBox.Show(e.Exception.Message, "ZombiesX Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }

    // launcher.log next to the other ZombiesX settings (%APPDATA%\ZombiesX)
    public static class Log
    {
        static readonly object Gate = new object();

        public static void Write(string line)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Config.Dir);
                    File.AppendAllText(Path.Combine(Config.Dir, "launcher.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine);
                }
            }
            catch
            {
                // logging must never break the launcher
            }
        }
    }
}
