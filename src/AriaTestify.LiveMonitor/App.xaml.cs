using System.Globalization;
using System.Windows;
using AriaTestify.LiveMonitor.Services;

namespace AriaTestify.LiveMonitor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length >= 3 &&
            string.Equals(e.Args[0], "--uia-worker", StringComparison.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var ownerProcessId = int.TryParse(e.Args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;
            var exitCode = UiaWorkerHost.Run(e.Args[1], ownerProcessId);
            Environment.ExitCode = exitCode;
            Shutdown(exitCode);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
