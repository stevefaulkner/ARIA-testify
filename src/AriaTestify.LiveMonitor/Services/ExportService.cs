using System.IO;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

public static class ExportService
{
    public static async Task WriteJsonAsync(string path, IEnumerable<AnnouncementRecord> records)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        };
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, records, options);
    }

    public static async Task WriteCsvAsync(string path, IEnumerable<AnnouncementRecord> records)
    {
        var builder = new StringBuilder();
        var headers = new[]
        {
            "Timestamp", "Method", "Event", "Priority", "Message", "Message source", "Trigger event", "Trigger element",
            "Trigger confidence", "Source name", "Source control type", "AutomationId", "Process", "Process ID",
            "DOM selector", "DOM source", "Page title", "URL", "Notification kind", "Notification processing",
            "Activity ID", "Browser options", "Notes"
        };
        builder.AppendLine(string.Join(',', headers.Select(Escape)));

        foreach (var item in records)
        {
            var values = new[]
            {
                item.Timestamp.ToString("O", CultureInfo.InvariantCulture), item.Method, item.EventName, item.Priority,
                item.Message, item.MessageSource, item.TriggerEvent, item.TriggerElement, item.TriggerConfidence, item.SourceName,
                item.SourceControlType, item.SourceAutomationId, item.SourceProcessName,
                item.SourceProcessId.ToString(CultureInfo.InvariantCulture), item.SourceSelector, item.SourceDom,
                item.DocumentTitle, item.Url, item.NotificationKind, item.NotificationProcessing, item.ActivityId,
                item.BrowserOptions, item.Notes
            };
            builder.AppendLine(string.Join(',', values.Select(Escape)));
        }

        await File.WriteAllTextAsync(path, builder.ToString(), new UTF8Encoding(true));
    }

    private static string Escape(string? value)
    {
        value ??= "";
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
