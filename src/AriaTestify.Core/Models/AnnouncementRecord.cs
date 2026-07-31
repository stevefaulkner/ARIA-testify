namespace AriaTestify.Core.Models;

public sealed class AnnouncementRecord
{
    public const string MissingUiaTextPlaceholder = "[No text exposed by the UI Automation provider]";
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public string Method { get; set; } = "";
    public string EventName { get; init; } = "";
    public string Message { get; set; } = "";
    public string MessageSource { get; set; } = "UI Automation provider";
    public string Priority { get; set; } = "";
    public string NotificationKind { get; init; } = "";
    public string NotificationProcessing { get; init; } = "";
    public string ActivityId { get; init; } = "";
    public string SourceName { get; init; } = "";
    public string SourceControlType { get; init; } = "";
    public string SourceAutomationId { get; init; } = "";
    public string SourceClassName { get; init; } = "";
    public string SourceFrameworkId { get; init; } = "";
    public int SourceProcessId { get; init; }
    public string SourceProcessName { get; init; } = "";
    public string SourceRuntimeId { get; init; } = "";
    public string SourceBounds { get; init; } = "";
    public string SourceDom { get; set; } = "";
    public string SourceSelector { get; set; } = "";
    public string TriggerEvent { get; set; } = "";
    public string TriggerElement { get; set; } = "";
    public string TriggerConfidence { get; set; } = "";
    public string Url { get; set; } = "";
    public string DocumentTitle { get; set; } = "";
    public string BrowserOptions { get; set; } = "";
    public string Notes { get; set; } = "";
    public bool BrowserEnriched { get; set; }

    public string TimestampDisplay => Timestamp.ToLocalTime().ToString("HH:mm:ss.fff");
    public string AttributionDisplay => BrowserEnriched ? "UIA + browser" : "UIA only";
}
