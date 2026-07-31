namespace AriaTestify.Core.Models;

public sealed class BrowserObservation
{
    public string Type { get; set; } = "";
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string Message { get; set; } = "";
    public string RegionText { get; set; } = "";
    public string MethodLabel { get; set; } = "";
    public string Politeness { get; set; } = "";
    public string SourceSelector { get; set; } = "";
    public string SourceHtml { get; set; } = "";
    public string SourceRole { get; set; } = "";
    public string SourceTag { get; set; } = "";
    public string TriggerEvent { get; set; } = "";
    public string TriggerSelector { get; set; } = "";
    public string TriggerHtml { get; set; } = "";
    public string TriggerConfidence { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string OptionsJson { get; set; } = "";
    public string FrameUrl { get; set; } = "";
    public string Status { get; set; } = "";
    public string Detail { get; set; } = "";
    public string ExtensionVersion { get; set; } = "";
    public int? TabId { get; set; }
    public int? FrameId { get; set; }
}
