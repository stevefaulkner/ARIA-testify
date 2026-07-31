using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

internal sealed class UiaWorkerMessage
{
    public string Type { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Message { get; init; } = "";
    public AnnouncementRecord? Record { get; init; }
}

internal enum UiaEventKind
{
    LiveRegion,
    Notification
}
