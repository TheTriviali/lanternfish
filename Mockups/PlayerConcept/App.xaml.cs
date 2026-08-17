using System;
using System.IO;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.PlayerConcept
{
    sealed partial class App : Application
    {
        public App()
        {
            try
            {
                RequiresPointerMode = ApplicationRequiresPointerMode.WhenRequested;
                InitializeComponent();
                UnhandledException += (sender, args) => LogFailure(args.Exception, "UnhandledException");
            }
            catch (Exception ex)
            {
                LogFailure(ex, "App constructor");
                throw;
            }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            try
            {
                var frame = Window.Current.Content as Frame;
                if (frame == null)
                {
                    frame = new Frame();
                    Window.Current.Content = frame;
                }

                if (frame.Content == null)
                {
                    frame.Navigate(typeof(MainPage));
                }

                Window.Current.Activate();
            }
            catch (Exception ex)
            {
                LogFailure(ex, "OnLaunched");
                throw;
            }
        }

        private static void LogFailure(Exception? exception, string phase)
        {
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "mockup-crash.log");
                File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {phase}\r\n{exception}\r\n\r\n");
            }
            catch
            {
                // Diagnostics must never replace the original activation failure.
            }
        }
    }
}
