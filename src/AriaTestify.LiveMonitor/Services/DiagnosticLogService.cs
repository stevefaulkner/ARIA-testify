using System.IO;
using System.Text;

namespace AriaTestify.LiveMonitor.Services;

public static class DiagnosticLogService
{
    private static readonly object Gate = new();

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ARIA Testify",
        "Live Monitor",
        "live-monitor.log");

    public static string BrowserBridgeLogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ARIA Testify",
        "Live Monitor",
        "browser-bridge.log");

    public static void Write(string category, string message)
    {
        try
        {
            lock (Gate)
            {
                var directory = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var entry = new StringBuilder()
                    .Append(DateTimeOffset.Now.ToString("O"))
                    .Append(" [")
                    .Append(category)
                    .Append("] ")
                    .AppendLine(message)
                    .ToString();
                File.AppendAllText(LogPath, entry);
            }
        }
        catch
        {
            // Diagnostics must never prevent the monitor from running.
        }
    }

    public static void Write(string category, Exception exception) =>
        Write(category, exception.ToString());
}
