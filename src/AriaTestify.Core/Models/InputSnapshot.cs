namespace AriaTestify.Core.Models;

public sealed class InputSnapshot
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public string EventName { get; init; } = "";
    public string Details { get; init; } = "";
    public string ElementDescription { get; init; } = "";
}
