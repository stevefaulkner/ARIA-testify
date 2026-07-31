using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows.Automation;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

internal sealed class UiaEventListener : IDisposable
{
    private readonly UiaEventKind _kind;
    private readonly int _ownerProcessId;
    private readonly int _ownProcessId = Environment.ProcessId;
    private readonly AutomationEventHandler _eventHandler;
    private readonly ManualResetEventSlim _stopSignal = new(false);
    private readonly ManualResetEventSlim _startedSignal = new(false);
    private Thread? _monitorThread;
    private AutomationElement? _root;
    private Exception? _startupException;
    private bool _subscribed;

    public UiaEventListener(UiaEventKind kind, int ownerProcessId)
    {
        _kind = kind;
        _ownerProcessId = ownerProcessId;
        _eventHandler = OnAutomationEvent;
    }

    public event EventHandler<AnnouncementRecord>? AnnouncementCaptured;

    public void Start()
    {
        if (_monitorThread is not null)
        {
            return;
        }

        _monitorThread = new Thread(MonitorThreadMain)
        {
            IsBackground = true,
            Name = $"ARIA Testify UIA {_kind} listener"
        };
        _monitorThread.SetApartmentState(ApartmentState.MTA);
        _monitorThread.Start();

        // This wait is intentionally unbounded. The listener runs in a disposable
        // child process, so the parent can terminate the process if a UIA provider
        // blocks registration. This avoids leaving an unabortable COM call in the UI.
        _startedSignal.Wait();

        if (_startupException is not null)
        {
            throw new InvalidOperationException($"The {_kind} UI Automation listener could not start.", _startupException);
        }
    }

    public void Stop()
    {
        _stopSignal.Set();
        if (_monitorThread is not null && _monitorThread != Thread.CurrentThread)
        {
            _monitorThread.Join(TimeSpan.FromSeconds(5));
        }
    }

    private void MonitorThreadMain()
    {
        try
        {
            _root = AutomationElement.RootElement;
            var eventId = GetEventId();
            Automation.AddAutomationEventHandler(eventId, _root, TreeScope.Subtree, _eventHandler);
            _subscribed = true;
            _startedSignal.Set();
            _stopSignal.Wait();
        }
        catch (Exception ex)
        {
            _startupException = ex;
            _startedSignal.Set();
        }
        finally
        {
            if (_subscribed && _root is not null)
            {
                try
                {
                    Automation.RemoveAutomationEventHandler(GetEventId(), _root, _eventHandler);
                }
                catch
                {
                    // Process shutdown must continue if the provider disappeared.
                }
            }
        }
    }

    private AutomationEvent GetEventId() => _kind == UiaEventKind.Notification
        ? AutomationElement.NotificationEvent
        : AutomationElementIdentifiers.LiveRegionChangedEvent;

    private void OnAutomationEvent(object sender, AutomationEventArgs eventArgs)
    {
        if (sender is not AutomationElement source)
        {
            return;
        }

        try
        {
            var processId = GetInt(source, AutomationElement.ProcessIdProperty);
            if (processId == _ownProcessId || processId == _ownerProcessId)
            {
                return;
            }

            var record = _kind == UiaEventKind.Notification
                ? CreateNotificationRecord(source, processId, eventArgs)
                : CreateLiveRegionRecord(source, processId);

            if (record.Message.Length == 0)
            {
                record = CopyWithMessage(
                    record,
                    AnnouncementRecord.MissingUiaTextPlaceholder,
                    "Unavailable from UI Automation provider");
            }

            AnnouncementCaptured?.Invoke(this, record);
        }
        catch
        {
            // UIA elements can disappear between an event and property retrieval.
        }
    }

    private static AnnouncementRecord CreateNotificationRecord(
        AutomationElement source,
        int processId,
        AutomationEventArgs eventArgs)
    {
        var notification = eventArgs as NotificationEventArgs;
        var message = notification?.DisplayString ?? ExtractMessage(source, source);

        return CreateBaseRecord(source, processId, new AnnouncementRecord
        {
            Timestamp = DateTimeOffset.Now,
            Method = "UIA notification (possible ariaNotify)",
            EventName = "UIA_NotificationEvent",
            Message = Normalize(message),
            NotificationKind = notification?.NotificationKind.ToString() ?? "",
            NotificationProcessing = notification?.NotificationProcessing.ToString() ?? "",
            ActivityId = notification?.ActivityId ?? ""
        });
    }

    private static AnnouncementRecord CreateLiveRegionRecord(AutomationElement source, int processId)
    {
        var liveRoot = FindLiveRoot(source) ?? source;
        var liveSetting = GetLiveSetting(liveRoot);

        return CreateBaseRecord(liveRoot, processId, new AnnouncementRecord
        {
            Timestamp = DateTimeOffset.Now,
            Method = "UIA live region",
            EventName = "UIA_LiveRegionChangedEvent",
            Message = Normalize(ExtractMessage(source, liveRoot)),
            Priority = liveSetting switch
            {
                AutomationLiveSetting.Assertive => "Assertive",
                AutomationLiveSetting.Polite => "Polite",
                _ => liveSetting.ToString()
            }
        });
    }

    private static AnnouncementRecord CreateBaseRecord(
        AutomationElement source,
        int processId,
        AnnouncementRecord record)
    {
        var bounds = GetRect(source, AutomationElement.BoundingRectangleProperty);
        return new AnnouncementRecord
        {
            Id = record.Id,
            Timestamp = record.Timestamp,
            Method = record.Method,
            EventName = record.EventName,
            Message = record.Message,
            MessageSource = record.MessageSource,
            Priority = record.Priority,
            NotificationKind = record.NotificationKind,
            NotificationProcessing = record.NotificationProcessing,
            ActivityId = record.ActivityId,
            SourceName = GetString(source, AutomationElement.NameProperty),
            SourceControlType = GetControlType(source),
            SourceAutomationId = GetString(source, AutomationElement.AutomationIdProperty),
            SourceClassName = GetString(source, AutomationElement.ClassNameProperty),
            SourceFrameworkId = GetString(source, AutomationElement.FrameworkIdProperty),
            SourceProcessId = processId,
            SourceProcessName = GetProcessName(processId),
            SourceRuntimeId = GetRuntimeId(source),
            SourceBounds = bounds,
            Notes = record.EventName == "UIA_NotificationEvent"
                ? "The platform event is a UIA notification. A supporting browser can use this event for ariaNotify, but native applications can raise it too. The browser companion is required for exact attribution."
                : "The platform event is a UIA live-region change. UIA exposes the live setting but not the originating HTML or ARIA semantics. The browser companion is required to distinguish explicit and implicit live regions."
        };
    }

    private static AnnouncementRecord CopyWithMessage(
        AnnouncementRecord source,
        string message,
        string messageSource) => new()
    {
        Id = source.Id,
        Timestamp = source.Timestamp,
        Method = source.Method,
        EventName = source.EventName,
        Message = message,
        MessageSource = messageSource,
        Priority = source.Priority,
        NotificationKind = source.NotificationKind,
        NotificationProcessing = source.NotificationProcessing,
        ActivityId = source.ActivityId,
        SourceName = source.SourceName,
        SourceControlType = source.SourceControlType,
        SourceAutomationId = source.SourceAutomationId,
        SourceClassName = source.SourceClassName,
        SourceFrameworkId = source.SourceFrameworkId,
        SourceProcessId = source.SourceProcessId,
        SourceProcessName = source.SourceProcessName,
        SourceRuntimeId = source.SourceRuntimeId,
        SourceBounds = source.SourceBounds,
        SourceDom = source.SourceDom,
        SourceSelector = source.SourceSelector,
        TriggerEvent = source.TriggerEvent,
        TriggerElement = source.TriggerElement,
        TriggerConfidence = source.TriggerConfidence,
        Url = source.Url,
        DocumentTitle = source.DocumentTitle,
        BrowserOptions = source.BrowserOptions,
        Notes = source.Notes,
        BrowserEnriched = source.BrowserEnriched
    };

    private static string ExtractMessage(AutomationElement eventSource, AutomationElement liveRoot)
    {
        var candidates = new List<string>();
        AddIfUseful(candidates, GetText(eventSource));
        AddIfUseful(candidates, GetString(eventSource, AutomationElement.NameProperty));
        AddIfUseful(candidates, GetValue(eventSource));

        if (!ReferenceEquals(eventSource, liveRoot))
        {
            AddIfUseful(candidates, GetText(liveRoot));
            AddIfUseful(candidates, GetString(liveRoot, AutomationElement.NameProperty));
            AddIfUseful(candidates, GetValue(liveRoot));
        }

        return candidates.OrderBy(value => value.Length).FirstOrDefault() ?? "";
    }

    private static void AddIfUseful(ICollection<string> values, string value)
    {
        value = Normalize(value);
        if (value.Length > 0 && !values.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            values.Add(value);
        }
    }

    private static string GetText(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) && pattern is TextPattern textPattern)
            {
                return textPattern.DocumentRange.GetText(-1) ?? "";
            }
        }
        catch
        {
        }

        return "";
    }

    private static string GetValue(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) && pattern is ValuePattern valuePattern)
            {
                return valuePattern.Current.Value ?? "";
            }
        }
        catch
        {
        }

        return "";
    }

    private static AutomationElement? FindLiveRoot(AutomationElement source)
    {
        var current = source;
        for (var depth = 0; depth < 24 && current is not null; depth++)
        {
            if (GetLiveSetting(current) != AutomationLiveSetting.Off)
            {
                return current;
            }

            try
            {
                current = TreeWalker.RawViewWalker.GetParent(current);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static AutomationLiveSetting GetLiveSetting(AutomationElement element)
    {
        try
        {
            var value = element.GetCurrentPropertyValue(AutomationElementIdentifiers.LiveSettingProperty, true);
            return value is AutomationLiveSetting setting ? setting : AutomationLiveSetting.Off;
        }
        catch
        {
            return AutomationLiveSetting.Off;
        }
    }

    private static string GetString(AutomationElement element, AutomationProperty property)
    {
        try
        {
            var value = element.GetCurrentPropertyValue(property, true);
            return value == AutomationElement.NotSupported ? "" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static int GetInt(AutomationElement element, AutomationProperty property)
    {
        try
        {
            var value = element.GetCurrentPropertyValue(property, true);
            return value is int number ? number : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static string GetControlType(AutomationElement element)
    {
        try
        {
            var value = element.GetCurrentPropertyValue(AutomationElement.ControlTypeProperty, true);
            return value is ControlType controlType
                ? controlType.ProgrammaticName.Replace("ControlType.", "")
                : "";
        }
        catch
        {
            return "";
        }
    }

    private static string GetRuntimeId(AutomationElement element)
    {
        try
        {
            return string.Join(".", element.GetRuntimeId());
        }
        catch
        {
            return "";
        }
    }

    private static string GetRect(AutomationElement element, AutomationProperty property)
    {
        try
        {
            var value = element.GetCurrentPropertyValue(property, true);
            if (value is System.Windows.Rect rect && !rect.IsEmpty)
            {
                return $"{rect.X:0.##},{rect.Y:0.##} {rect.Width:0.##}x{rect.Height:0.##}";
            }
        }
        catch
        {
        }

        return "";
    }

    private static string GetProcessName(int processId)
    {
        try
        {
            return Process.GetProcessById(processId).ProcessName;
        }
        catch
        {
            return "";
        }
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public void Dispose()
    {
        Stop();
        _stopSignal.Dispose();
        _startedSignal.Dispose();
        GC.SuppressFinalize(this);
    }
}
